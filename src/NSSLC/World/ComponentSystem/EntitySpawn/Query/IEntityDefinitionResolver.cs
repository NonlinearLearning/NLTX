namespace Terraria.Share.Entities;

/// <summary>Read-only lookup from a definition id to the immutable entity composition.</summary>
/// <remarks>
/// 生成 owner 只需要"按 id 取定义"这一个能力。要求一个可写的定义注册表会把内容目录的
/// 可变面暴露给生成方，也会让内容族无法把自己的定义表封口后再交出来。
/// </remarks>
public interface IEntityDefinitionResolver
{
  /// <summary>Resolves one definition; returns false when the id is not registered.</summary>
  bool TryResolve(EntityId id, out EntityDefinition definition);
}
