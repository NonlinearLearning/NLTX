using Terraria.Share.Entities;

namespace Terraria.Share.Emission;

/// <summary>Read-only lookup from a content id to the entity definition it spawns.</summary>
/// <remarks>
/// 内容族只暴露"这条内容 id 对应哪个实体定义"这一个只读事实。发射域因此不认识投射物、
/// NPC 射击或链式弹的任何类型，也不需要可写的定义注册表。
/// <para>
/// 这是 B2 要求的通用解析端口：内容 id 是文本，映射由内容域自己给出；
/// 生成 owner 只认实体定义 id，两者之间不需要一个内容族专属处理器。
/// </para>
/// </remarks>
public interface IEmissionContentResolver
{
  /// <summary>Resolves one content id; returns false when the content is not registered.</summary>
  bool TryResolve(string contentId, out EntityId definition);
}
