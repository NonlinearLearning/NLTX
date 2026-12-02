using System;

namespace NSSLC.Infrastructure.Scheduling.Binding.Analyzer;

/// <summary>Marks the class whose attributes declare one binding definition.</summary>
/// <remarks>
/// 声明写在源码里，编译器适配层才能在不执行任何工厂、不构造任何世界的情况下读到它。
/// 属性只承载静态可判定的部分：定义 id、版本、边界与槽位签名。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class SubgraphDefinitionAttribute : Attribute
{
  /// <summary>声明一个定义。</summary>
  /// <param name="id">定义 id。</param>
  public SubgraphDefinitionAttribute(string id)
  {
    Id = id;
  }

  /// <summary>Gets the definition id.</summary>
  public string Id { get; }

  /// <summary>Gets or sets the definition version.</summary>
  public long Version { get; set; } = 1;
}

/// <summary>Declares one binding boundary of the surrounding definition.</summary>
/// <remarks>
/// 槽位用稳定文本表示，不在这里写运行时类型：编译期只判定签名与身份，组件身份解析仍归编目。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SubgraphBoundaryAttribute : Attribute
{
  /// <summary>声明一个绑定边界。</summary>
  /// <param name="id">边界身份。</param>
  /// <param name="slots">对外的槽位签名，顺序不参与身份。</param>
  public SubgraphBoundaryAttribute(string id, params string[] slots)
  {
    Id = id;
    Slots = slots ?? Array.Empty<string>();
  }

  /// <summary>Gets the boundary identity.</summary>
  public string Id { get; }

  /// <summary>Gets the declared slot signature.</summary>
  public string[] Slots { get; }
}
