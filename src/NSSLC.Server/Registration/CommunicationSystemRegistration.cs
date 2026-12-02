using System;
using System.Collections.Generic;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Network;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;
using Terraria.Share.Items;

namespace Terraria.Server;

/// <summary>Creates the ordered ECS registrations for the communication bridge.</summary>
/// <remarks>
/// Assembly wiring belongs to the server host, not to the component library: the library publishes
/// systems, the host decides which of them run and in what order.
/// </remarks>
public static class CommunicationSystemRegistration
{
  /// <summary>
  /// Creates the communication registrations with the gameplay adapter as the packet owner.
  /// The adapter captures domain intents; callers register the corresponding commit systems in
  /// their normal phases.
  /// </summary>
  public static IReadOnlyList<EcsServerSystemRegistration> CreateGame(
      ArchWorld world,
      IEntityRuntimeResolver runtimeResolver,
      CombatAttackCatalog attackDefinitions,
      ICommunicationOutboundPort outbound,
      IItemQuery worldItems,
      GameCommunicationOptions? options = null,
      TerrariaProtocolOptions? protocolOptions = null,
      CommunicationSessionIngress? ingress = null,
      ICommunicationSessionPlayerLifecycle? playerLifecycle = null,
      CommunicationIngressPreparationSystem? preparation = null,
      IEnumerable<ComponentSystemType>? outboundProjectionDependencies = null,
      ICommunicationIngressGateway? gateway = null,
      IServerCoordinationIngress? coordination = null)
  {
    ArgumentNullException.ThrowIfNull(runtimeResolver);
    ArgumentNullException.ThrowIfNull(attackDefinitions);
    ArgumentNullException.ThrowIfNull(worldItems);
    return Create(
        world,
        new TerrariaProtocolAdmissionHandler(
            new GameCommunicationAdapter(
                world,
                runtimeResolver,
                attackDefinitions,
                worldItems,
                options),
            protocolOptions),
        outbound,
        ingress,
        playerLifecycle,
        preparation,
        outboundProjectionDependencies,
        gateway,
        coordination);
  }

  public static IReadOnlyList<EcsServerSystemRegistration> Create(
      ArchWorld world,
      ICommunicationPacketHandler packetHandler,
      ICommunicationOutboundPort outbound)
  {
    return Create(world, packetHandler, outbound, null, null);
  }

  public static IReadOnlyList<EcsServerSystemRegistration> Create(
      ArchWorld world,
      ICommunicationPacketHandler packetHandler,
      ICommunicationOutboundPort outbound,
      CommunicationSessionIngress? ingress,
      ICommunicationSessionPlayerLifecycle? playerLifecycle,
      CommunicationIngressPreparationSystem? preparation = null,
      IEnumerable<ComponentSystemType>? outboundProjectionDependencies = null,
      ICommunicationIngressGateway? gateway = null,
      IServerCoordinationIngress? coordination = null)
  {
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(packetHandler);
    ArgumentNullException.ThrowIfNull(outbound);
    List<EcsServerSystemRegistration> registrations = [];
    if (preparation is null && ingress is not null)
    {
      preparation = new CommunicationIngressPreparationSystem(
          world,
          ingress,
          playerLifecycle);
    }

    if (preparation is not null)
    {
      registrations.Add(new EcsServerSystemRegistration(
          ComponentSystemType.CommunicationIngressPreparation,
          preparation,
          structurallyWrites: true));
    }

    registrations.Add(new EcsServerSystemRegistration(
        ComponentSystemType.CommunicationSessionTick,
        new CommunicationSessionTickSystem(
            world,
            packetHandler,
            gateway,
            coordination,
            preparation),
        reason: preparation is null
            ? null
            : "Ingress facts must be captured before session packet handling reads them."));
    if (preparation is not null)
    {
      // 会话关闭走 CommitPendingClosures(commands)，里面是 commands.Destroy 与 DestroyPlayer：
      // 这是结构写，必须申报，否则屏障一旦排在它之前，录进缓冲的销毁永远不会播放。
      registrations.Add(new EcsServerSystemRegistration(
          ComponentSystemType.CommunicationSessionCommit,
          new CommunicationSessionCommitSystem(world, preparation),
          reason: "Session closures are structural ECS writes played back at the Commit barrier.",
          structurallyWrites: true));
    }

    registrations.Add(new EcsServerSystemRegistration(
        ComponentSystemType.CommunicationOutboundProjection,
        new CommunicationOutboundProjectionSystem(world, outbound),reason: outboundProjectionDependencies is null
            ? null
            : "All gameplay outbound projections must populate session buffers before delivery.",
        readsFreshEntities: true));
    return registrations.AsReadOnly();
  }
}