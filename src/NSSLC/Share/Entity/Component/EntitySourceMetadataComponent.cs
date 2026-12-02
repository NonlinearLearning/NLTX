using System;

namespace Terraria.Share.Entities;

/// <summary>Captures immutable source attribution for one entity instance.</summary>
/// <remarks>
/// 与 <see cref="EntityOwnerComponent" /> 分开：owner 是可解析的实体句柄，
/// source 是"由哪一类内容的哪一条产生的"这段不可解析的文本归因。两者同时存在，
/// 因为销毁后的 owner 句柄不能再回答"它原本从哪来"。
/// </remarks>
public readonly record struct EntitySourceMetadataComponent
{
  public EntitySourceMetadataComponent(
      string sourceKind,
      string sourceId,
      long sourceRevision = 0)
  {
    if (string.IsNullOrWhiteSpace(sourceKind))
    {
      throw new ArgumentException("An entity source kind is required.", nameof(sourceKind));
    }

    if (string.IsNullOrWhiteSpace(sourceId))
    {
      throw new ArgumentException("An entity source id is required.", nameof(sourceId));
    }

    if (sourceRevision < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(sourceRevision));
    }

    SourceKind = sourceKind;
    SourceId = sourceId;
    SourceRevision = sourceRevision;
  }

  public string SourceKind { get; }

  public string SourceId { get; }

  public long SourceRevision { get; }
}
