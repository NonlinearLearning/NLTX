using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Arch.Core;
using Arch.System;
using Terraria.Share.Entities;
using Terraria.Scheduling.Dag;
using Terraria.Scheduling;
using ArchWorld = Arch.Core.World;

namespace Terraria.Share.Entities;

/// <summary>
/// NSSLC's ECS composition and update boundary.
///
/// The host owns the server clock and calls <see cref="Update"/>. Arch.System owns system
/// lifecycle dispatch; this type does not replace <see cref="Group{T}"/> with another scheduler.
/// </summary>
/// <remarks>
/// The tick is one <see cref="EcsSegmentPlan{TKey}"/>: an ordered list of segments and exactly one
/// structural barrier. The server does not derive an order of its own; it hands the plan to
/// <see cref="EcsBarrierExecutor{TKey, TContext}"/> and supplies playback as the barrier callback.
/// </remarks>
public sealed class EcsServer : IDisposable
{
  private readonly EcsSegmentPlan<ComponentSystemType> _segmentPlan;
  private readonly EcsBarrierExecutor<ComponentSystemType, EcsServerTickContext> _executor;
  private readonly Action<EcsServerTickContext> _playbackBarrier;
  private readonly IReadOnlyList<EcsServerSystemRegistration> _orderedRegistrations;
  private readonly IReadOnlyList<ComponentSystemType> _orderedRegistrationKeys;
  private readonly IReadOnlyList<TimedSystem> _timedSystems;
  private readonly EcsCoordinationRuleSet _coordinationRules;
  private readonly ComponentCatalog? _runtimeCatalog;
  private readonly GraphHash _runtimeGraphHash;
  private readonly PlanVersion _runtimePlanVersion;
  private readonly DynamicPlan? _runtimePlan;
  private readonly Dictionary<ComponentId, object> _ownerStates = [];
  private readonly bool _ownsWorld;
  private EcsServerCommandBuffer? _activeCommands;
  private long _lastTick = -1;
  private bool _initialized;
  private bool _updating;
  private bool _faulted;
  private bool _disposed;

  private EcsServer(
      ArchWorld world,
      IEnumerable<EcsServerSystemRegistration> registrations,
      EcsCoordinationRuleSet coordinationRules,
      EcsSegmentPlan<ComponentSystemType> segmentPlan,
      ComponentCatalog? runtimeCatalog,
      GraphHash runtimeGraphHash,
      PlanVersion runtimePlanVersion,
      DynamicPlan? runtimePlan,
      bool ownsWorld)
  {
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(registrations);
    ArgumentNullException.ThrowIfNull(coordinationRules);
    ArgumentNullException.ThrowIfNull(segmentPlan);

    List<EcsServerSystemRegistration> registrationList = [];
    List<ISystem<EcsServerTickContext>> registeredSystems = [];
    foreach (EcsServerSystemRegistration? registration in registrations)
    {
      if (registration is null)
      {
        throw new ArgumentException(
            "The NSSLC ECS registration collection cannot contain null values.",
            nameof(registrations));
      }

      bool alreadyRegistered = false;
      foreach (ISystem<EcsServerTickContext> registeredSystem in registeredSystems)
      {
        if (ReferenceEquals(registeredSystem, registration.System))
        {
          alreadyRegistered = true;
          break;
        }
      }

      if (alreadyRegistered)
      {
        throw new ArgumentException(
            "The same Arch system instance cannot be registered more than once.",
            nameof(registrations));
      }

      registeredSystems.Add(registration.System);
      registrationList.Add(registration);
    }

    // 注册声明序只作为段内的稳定破平和覆盖校验输入；段序由 segmentPlan 决定。
    IReadOnlyList<ScheduledRegistration> schedule = ValidateRegistrations(registrationList);

    World = world;
    _segmentPlan = segmentPlan;
    _runtimeCatalog = runtimeCatalog;
    _runtimeGraphHash = runtimeGraphHash;
    _runtimePlanVersion = runtimePlanVersion;
    _runtimePlan = runtimePlan;
    ValidateSegmentCoverage(_segmentPlan, schedule);

    Dictionary<ComponentSystemType, EcsServerSystemRegistration> registrationByKey = [];
    Dictionary<ComponentSystemType, ISystem<EcsServerTickContext>> systemsByKey = [];
    List<TimedSystem> timedSystems = [];
    foreach (ScheduledRegistration entry in schedule)
    {
      registrationByKey[entry.Key] = entry.Registration;
      TimedSystem timedSystem = new(
          entry.Registration,
          entry.Key,
          runtimeCatalog,
          runtimeGraphHash,
          runtimePlanVersion,
          runtimePlan,
          _ownerStates);
      timedSystems.Add(timedSystem);
      systemsByKey[entry.Key] = timedSystem;
    }

    _executor = EcsBarrierExecutor<ComponentSystemType, EcsServerTickContext>.Create(
        _segmentPlan,
        systemsByKey);
    _timedSystems = timedSystems.AsReadOnly();
    _playbackBarrier = PlaybackStructuralChanges;

    List<EcsServerSystemRegistration> orderedRegistrations = [];
    List<ComponentSystemType> orderedKeys = [];
    for (int segmentIndex = 0; segmentIndex < _executor.SegmentCount; segmentIndex++)
    {
      foreach (ComponentSystemType key in _executor.KeysOf(segmentIndex))
      {
        orderedRegistrations.Add(registrationByKey[key]);
        orderedKeys.Add(key);
      }
    }

    // 协作规则只能检查 tick 真正会走的顺序：计划排好的序才是权威，注册书写序不是。
    ValidateCoordinationRules(orderedRegistrations, coordinationRules);
    _orderedRegistrations = orderedRegistrations.AsReadOnly();
    _orderedRegistrationKeys = orderedKeys.AsReadOnly();
    _coordinationRules = coordinationRules;
    _ownsWorld = ownsWorld;
  }

  /// <summary>Creates an NSSLC server that runs the supplied segment plan.</summary>
  /// <param name="world">The Arch world this server owns the update boundary for.</param>
  /// <param name="registrations">The systems to run, with their keys.</param>
  /// <param name="segmentPlan">The segments and the barrier position.</param>
  /// <param name="ownsWorld">Whether disposing this server disposes the world.</param>
  public static EcsServer Create(
      ArchWorld world,
      IEnumerable<EcsServerSystemRegistration> registrations,
      EcsSegmentPlan<ComponentSystemType> segmentPlan,
      bool ownsWorld = false,
      ComponentCatalog? runtimeCatalog = null,
      GraphHash runtimeGraphHash = default,
      PlanVersion runtimePlanVersion = default,
      DynamicPlan? runtimePlan = null)
  {
    ArgumentNullException.ThrowIfNull(segmentPlan);
    return new EcsServer(
        world,
        registrations,
        EcsCoordinationRuleSet.Empty,
        segmentPlan,
        runtimeCatalog,
        runtimeGraphHash,
        runtimePlanVersion,
        runtimePlan,
        ownsWorld);
  }

  /// <summary>Creates an NSSLC server that runs the supplied segment plan and coordination rules.</summary>
  /// <remarks>
  /// The rules are evaluated against the order the plan produced, so they can only reject that
  /// order. A violation throws before any system is initialized.
  /// </remarks>
  /// <param name="world">The Arch world this server owns the update boundary for.</param>
  /// <param name="registrations">The systems to run, with their keys.</param>
  /// <param name="coordinationRules">Rules the planned order must also satisfy.</param>
  /// <param name="ownsWorld">Whether disposing this server disposes the world.</param>
  public static EcsServer Create(
      ArchWorld world,
      IEnumerable<EcsServerSystemRegistration> registrations,
      EcsSegmentPlan<ComponentSystemType> segmentPlan,
      EcsCoordinationRuleSet coordinationRules,
      bool ownsWorld = false,
      ComponentCatalog? runtimeCatalog = null,
      GraphHash runtimeGraphHash = default,
      PlanVersion runtimePlanVersion = default,
      DynamicPlan? runtimePlan = null)
  {
    ArgumentNullException.ThrowIfNull(segmentPlan);
    ArgumentNullException.ThrowIfNull(coordinationRules);
    return new EcsServer(
        world,
        registrations,
        coordinationRules,
        segmentPlan,
        runtimeCatalog,
        runtimeGraphHash,
        runtimePlanVersion,
        runtimePlan,
        ownsWorld);
  }

  /// <summary>The Arch world organized by this server boundary.</summary>
  public ArchWorld World { get; }

  /// <summary>Gets registrations in their validated execution order.</summary>
  public IReadOnlyList<EcsServerSystemRegistration> OrderedRegistrations =>
      _orderedRegistrations;

  /// <summary>
  /// Gets the effective keys in execution order.
  /// </summary>
  /// <remarks>
  /// Every position names a defined <see cref="ComponentSystemType"/> member, so the property is a
  /// total report: a caller never sees a placeholder, a synthetic name, or null here.
  /// </remarks>
  public IReadOnlyList<ComponentSystemType> OrderedRegistrationKeys => _orderedRegistrationKeys;

  /// <summary>Gets the segment plan this server runs.</summary>
  public EcsSegmentPlan<ComponentSystemType> SegmentPlan => _segmentPlan;

  /// <summary>Gets the last update's per-segment cost, in milliseconds.</summary>
  public IReadOnlyList<double> SegmentMilliseconds => _executor.SegmentMilliseconds;

  /// <summary>Gets a one-line description of the slowest segments from the last update.</summary>
  public IReadOnlyList<string> DescribeSlowestSegments(int count = 3)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
    if (count > _executor.SegmentCount)
    {
      count = _executor.SegmentCount;
    }

    List<int> order = new(_executor.SegmentCount);
    for (int index = 0; index < _executor.SegmentCount; index++)
    {
      order.Add(index);
    }

    order.Sort((left, right) =>
        _executor.SegmentMilliseconds[right].CompareTo(_executor.SegmentMilliseconds[left]));
    List<string> lines = new(count);
    for (int index = 0; index < count; index++)
    {
      int segment = order[index];
      IReadOnlyList<ComponentSystemType> keys = _executor.KeysOf(segment);
      string label = keys.Count <= 2
          ? string.Join("+", keys)
          : $"{keys[0]}+{keys.Count - 1}more";
      lines.Add($"{segment}::{label}={_executor.SegmentMilliseconds[segment]:F1}ms");
    }

    return lines;
  }

  /// <summary>Gets the coordination rules this server was built with.</summary>
  public IReadOnlyList<EcsCoordinationRule> CoordinationRules => _coordinationRules.Rules;

  public ComponentCatalog? RuntimeComponentCatalog => _runtimeCatalog;

  public GraphHash RuntimeGraphHash => _runtimeGraphHash;

  public PlanVersion RuntimePlanVersion => _runtimePlanVersion;

  public DynamicPlan? RuntimePlan => _runtimePlan;

  /// <summary>Gets the last successfully completed tick, or -1 before the first update.</summary>
  public long LastTick => _lastTick;

  public bool IsInitialized => _initialized;

  public bool IsFaulted => _faulted;

  /// <summary>Initializes every registered Arch system exactly once.</summary>
  public void Initialize()
  {
    EnsureUsable();
    if (_initialized)
    {
      throw new InvalidOperationException("The NSSLC ECS server is already initialized.");
    }

    try
    {
      _executor.Initialize();
      _initialized = true;
    }
    catch
    {
      _faulted = true;
      throw;
    }
  }

  /// <summary>
  /// 按累计耗时从高到低列出最慢的若干个系统，供定位单 tick 尖峰来自哪个系统。
  /// </summary>
  /// <remarks>
  /// 副作用登记：本方法只读取计时累加值并排序，不产生 I/O、不修改调度或系统状态。
  /// 调用频率应受控（例如仅在慢 tick 告警时节流调用）。
  /// </remarks>
  public IReadOnlyList<string> DescribeSlowestSystems(int count = 5)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
    return
    [
        .. _timedSystems
            .OrderByDescending(static system => system.TotalMilliseconds)
            .Take(count)
            .Select(static system =>
                $"{system.Key}={system.TotalMilliseconds:F0}ms/hi{system.MaxMilliseconds:F1}"),
    ];
  }

  /// <summary>
  /// Runs one complete system group update. The host supplies the authoritative tick and time
  /// step; no wall clock or background task is created here.
  /// </summary>
  /// <remarks>
  /// 一个 tick 按计划的段序运行，并在计划屏障位恰好播放一次结构命令。
  /// 屏障未执行是缺陷，不能静默延迟到 tick 末尾。
  /// </remarks>
  public void Update(long tick, float deltaTime)
  {
    EnsureUsable();
    if (!_initialized)
    {
      throw new InvalidOperationException("The NSSLC ECS server must be initialized first.");
    }

    if (_updating)
    {
      throw new InvalidOperationException("NSSLC ECS updates cannot be reentered.");
    }

    if (tick < 0 || (_lastTick >= 0 && tick != _lastTick + 1))
    {
      throw new ArgumentOutOfRangeException(nameof(tick),
          "The ECS tick must be nonnegative and advance by exactly one logical step.");
    }

    if (!float.IsFinite(deltaTime) || deltaTime <= 0f)
    {
      throw new ArgumentOutOfRangeException(nameof(deltaTime),
          "The ECS delta time must be finite and positive.");
    }

    using EcsServerCommandBuffer commands = new(World, tick, nameof(EcsServer));
    var context = new EcsServerTickContext(World, tick, deltaTime, commands);
    _activeCommands = commands;
    _updating = true;
    try
    {
      _executor.Update(in context, _playbackBarrier);
      if (!commands.IsPlayedBack)
      {
        throw new InvalidOperationException(
            "The ECS tick finished without playing back the structural command buffer; the " +
            "barrier segment of the plan never ran.");
      }

      _lastTick = tick;
    }
    catch (Exception failure)
    {
      _faulted = true;
      // 50 个系统里抛一个，光看栈要翻很久：把失败的系统键附在消息前，原异常与栈照原样保留。
      ComponentSystemType? key = _executor.LastFailureKey;
      if (key is not null && !failure.Message.Contains(key.Value.ToString(), StringComparison.Ordinal))
      {
        throw new InvalidOperationException(
            $"ECS tick {tick} failed in system '{key.Value}': {failure.Message}", failure);
      }

      throw;
    }
    finally
    {
      _updating = false;
      _activeCommands = null;
    }
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    try
    {
      _executor.Dispose();
    }
    finally
    {
      if (_ownsWorld)
      {
        World.Dispose();
      }
    }
  }

  private void EnsureUsable()
  {
    ObjectDisposedException.ThrowIf(_disposed, this);
    if (_faulted)
    {
      throw new InvalidOperationException(
          "The NSSLC ECS server faulted during an update and must be disposed.");
    }
  }

  /// <summary>
  /// Rejects a plan that does not name every registration exactly once before the first update.
  /// </summary>
  private static void ValidateSegmentCoverage(
      EcsSegmentPlan<ComponentSystemType> plan,
      IReadOnlyList<ScheduledRegistration> schedule)
  {
    List<ComponentSystemType> keys = new(schedule.Count);
    foreach (ScheduledRegistration entry in schedule)
    {
      keys.Add(entry.Key);
    }

    IReadOnlyList<string> findings = plan.ValidateCoverage(keys);
    if (findings.Count == 0)
    {
      return;
    }

    throw new EcsServerSchedulingException(
        EcsServerSchedulingFailureKind.MissingDependency,
        "The segment plan does not describe the registrations exactly: " +
        string.Join(" | ", findings));
  }

  /// <summary>Plays the active tick command buffer at the plan's single barrier.</summary>
  private void PlaybackStructuralChanges(EcsServerTickContext context)
  {
    EcsServerCommandBuffer commands = _activeCommands ??
        throw new InvalidOperationException(
            "The ECS tick barrier ran outside an update; no command buffer is active.");
    commands.Playback(World);
  }

  /// <summary>
  /// Rejects a schedule that violates a loaded collaboration rule. Collects every violation so a
  /// contract review sees the whole gap in one run instead of one line per rebuild.
  /// </summary>
  private static void ValidateCoordinationRules(
      IReadOnlyList<EcsServerSystemRegistration> orderedRegistrations,
      EcsCoordinationRuleSet rules)
  {
    if (rules.Count == 0)
    {
      return;
    }

    Dictionary<ComponentSystemType, int> positions = [];
    Dictionary<ComponentSystemType, EcsServerSystemRegistration> byKey = [];
    for (int index = 0; index < orderedRegistrations.Count; index++)
    {
      EcsServerSystemRegistration entry = orderedRegistrations[index];
      positions[entry.Key] = index;
      byKey[entry.Key] = entry;
    }

    List<string> violations = [];
    foreach (EcsCoordinationRule rule in rules.Rules)
    {
      string? violation = rule.Kind switch
      {
        EcsCoordinationRuleKind.Before => ValidateBefore(rule, positions),
        EcsCoordinationRuleKind.RequiresReason => ValidateReason(rule, byKey),
        _ => $"Unsupported coordination rule kind '{rule.Kind}' on key '{rule.Key}'."
      };
      if (violation is not null)
      {
        violations.Add(violation);
      }
    }

    if (violations.Count == 0)
    {
      return;
    }

    throw new EcsServerSchedulingException(
        EcsServerSchedulingFailureKind.CoordinationRuleViolation,
        $"The ECS schedule violates {violations.Count} coordination rule(s): " +
        string.Join(" | ", violations));
  }

  private static string? ValidateBefore(
      in EcsCoordinationRule rule,
      IReadOnlyDictionary<ComponentSystemType, int> positions)
  {
    string? missing = null;
    if (!positions.ContainsKey(rule.Key))
    {
      missing = rule.Key.ToString();
    }
    else if (!positions.ContainsKey(rule.OtherKey!.Value))
    {
      missing = rule.OtherKey.Value.ToString();
    }

    if (missing is not null)
    {
      return $"rule before {rule.Key} {rule.OtherKey} names unregistered key '{missing}'.";
    }

    return positions[rule.Key] < positions[rule.OtherKey!.Value]
        ? null
        : $"key '{rule.Key}' is required to run before '{rule.OtherKey!.Value}'.";
  }

  private static string? ValidateReason(
      in EcsCoordinationRule rule,
      IReadOnlyDictionary<ComponentSystemType, EcsServerSystemRegistration> byKey)
  {
    if (!byKey.TryGetValue(rule.Key, out EcsServerSystemRegistration? entry))
    {
      return $"rule requires a reason for unregistered key '{rule.Key}'.";
    }

    string? reason = entry.Reason;
    return string.IsNullOrWhiteSpace(reason)
        ? $"key '{rule.Key}' must state a non-empty registration reason."
        : null;
  }

  /// <summary>
  /// Arranges registrations in the order they were declared, with no graph involved.
  /// </summary>
  /// <remarks>
  /// This is the path for callers that build a server without an execution graph. It preserves the
  /// declaration order and nothing else: there is no dependency resolution here, because an order
  /// that is not written into a graph does not exist.
  /// </remarks>
  private static IReadOnlyList<ScheduledRegistration> ValidateRegistrations(
      IReadOnlyList<EcsServerSystemRegistration> registrations)
  {
    List<ScheduledRegistration> entries = [];
    Dictionary<ComponentSystemType, ScheduledRegistration> byKey = [];
    for (int index = 0; index < registrations.Count; index++)
    {
      EcsServerSystemRegistration registration = registrations[index];
      ScheduledRegistration entry = new(index, registration.Key, registration);
      if (!byKey.TryAdd(entry.Key, entry))
      {
        ScheduledRegistration existing = byKey[entry.Key];
        throw new EcsServerSchedulingException(
            EcsServerSchedulingFailureKind.DuplicateKey,
            $"Duplicate ECS registration key '{registration.Key}' at registration indexes " +
            $"{existing.RegistrationIndex} and {index}.");
      }

      entries.Add(entry);
    }

    return entries.AsReadOnly();
  }

  private sealed record ScheduledRegistration(
      int RegistrationIndex,
      ComponentSystemType Key,
      EcsServerSystemRegistration Registration);

  /// <summary>
  /// 透明包装一个系统并记录其 <c>Update</c> 耗时。只做计时，不改变调用顺序、不吞异常、
  /// 不触碰上下文；诊断关闭时开销为每系统每 tick 两次时间戳读取。
  /// </summary>
  private sealed class TimedSystem : ISystem<EcsServerTickContext>
  {
    private readonly ISystem<EcsServerTickContext> _inner;
    private long _totalTicks;
    private long _maxTicks;
    private long _calls;
    private readonly ComponentCatalog? _runtimeCatalog;
    private readonly GraphHash _runtimeGraphHash;
    private readonly PlanVersion _runtimePlanVersion;
    private readonly DynamicPlan? _runtimePlan;
    private readonly IDictionary<ComponentId, object> _ownerStates;

    public TimedSystem(
        EcsServerSystemRegistration registration,
        ComponentSystemType key,
        ComponentCatalog? runtimeCatalog,
        GraphHash runtimeGraphHash,
        PlanVersion runtimePlanVersion,
        DynamicPlan? runtimePlan,
        IDictionary<ComponentId, object> ownerStates)
    {
      ArgumentNullException.ThrowIfNull(registration);
      _inner = registration.System;
      Key = key;
      _runtimeCatalog = runtimeCatalog;
      _runtimeGraphHash = runtimeGraphHash;
      _runtimePlanVersion = runtimePlanVersion;
      _runtimePlan = runtimePlan;
      _ownerStates = ownerStates ?? throw new ArgumentNullException(nameof(ownerStates));
      _registrationReads = registration.RuntimeReads;
      _registrationWrites = registration.RuntimeWrites;
    }

    public ComponentSystemType Key { get; }

    public double TotalMilliseconds => _totalTicks * 1000d / Stopwatch.Frequency;
    public double MaxMilliseconds => _maxTicks * 1000d / Stopwatch.Frequency;
    public long Calls => _calls;

    public void Initialize() => _inner.Initialize();
    public void Dispose() => _inner.Dispose();
    public void BeforeUpdate(in EcsServerTickContext context) => _inner.BeforeUpdate(in context);
    public void AfterUpdate(in EcsServerTickContext context) => _inner.AfterUpdate(in context);

    public void Update(in EcsServerTickContext context)
    {
      long started = Stopwatch.GetTimestamp();
      EcsRuntimeAccessFrame? frame = null;
      try
      {
        EcsServerTickContext bound = BindRuntimeAccess(in context, out frame);
        _inner.Update(in bound);
      }
      finally
      {
        frame?.Invalidate();
        long elapsed = Stopwatch.GetTimestamp() - started;
        _totalTicks += elapsed;
        if (elapsed > _maxTicks)
        {
          _maxTicks = elapsed;
        }

        _calls++;
      }
    }

    private EcsServerTickContext BindRuntimeAccess(
        in EcsServerTickContext context,
        out EcsRuntimeAccessFrame? frame)
    {
      if (_runtimeCatalog is null ||
          !_runtimePlanVersion.IsValid ||
          !_runtimeGraphHash.IsValid)
      {
        frame = null;
        return context;
      }

      frame = new EcsRuntimeAccessFrame(
          context.World,
          _runtimeCatalog,
          context.Tick,
          _runtimePlanVersion,
          _runtimeGraphHash,
          new NodeId(Key.ToString()),
          _runtimePlan is not null && _runtimePlan.ContainsNode(new NodeId(Key.ToString()))
              ? _runtimePlan.GetNode(new NodeId(Key.ToString())).GroupId
              : new CollaborationGroupId("server.runtime"),
          _runtimePlan is not null && _runtimePlan.ContainsNode(new NodeId(Key.ToString()))
              ? _runtimePlan.GetNode(new NodeId(Key.ToString())).RuntimeReads
              : _registrationReads,
          _runtimePlan is not null && _runtimePlan.ContainsNode(new NodeId(Key.ToString()))
              ? _runtimePlan.GetNode(new NodeId(Key.ToString())).RuntimeWrites
              : _registrationWrites,
          _ownerStates);
      return context with { RuntimeAccess = frame };
    }

    private IReadOnlyList<ComponentId> _registrationReads = Array.Empty<ComponentId>();
    private IReadOnlyList<ComponentId> _registrationWrites = Array.Empty<ComponentId>();
  }
}
