using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace NSSLC.Infrastructure.Scheduling.Binding.Analyzer;

/// <summary>Checks a source-declared binding definition while C# is compiling it.</summary>
/// <remarks>
/// 这里只判定源码里已经写死的东西：重复的边界身份、空签名、以及两个边界拥有同一份槽位签名。
/// 最后一条正是设计 §6.3 的反例——两个各自合法的子图无法被同一组组件唯一选中——所以它在编译期
/// 就该失败，而不是等宿主启动后再报歧义。
/// <para>
/// 分析器只读源码里的特性实参，不绑定语义、不执行用户代码、不构造工厂、不加载内容、不访问世界。
/// 槽位签名按稳定文本排序后比较，因此参数顺序不参与身份，与运行时规范化保持同一条规则。
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SubgraphDeclarationAnalyzer : DiagnosticAnalyzer
{
  /// <summary>号段前缀，append-only。</summary>
  public const string DiagnosticIdPrefix = "ECSB";

  private const string Category = "Scheduling.Binding";
  private const string DefinitionAttribute = "SubgraphDefinition";
  private const string BoundaryAttribute = "SubgraphBoundary";

  private static readonly DiagnosticDescriptor MissingDefinitionId = new(
      DiagnosticIdPrefix + "001",
      "Binding definition needs an id",
      "Subgraph definition on '{0}' declares an empty id",
      Category,
      DiagnosticSeverity.Error,
      isEnabledByDefault: true);

  private static readonly DiagnosticDescriptor EmptyBoundary = new(
      DiagnosticIdPrefix + "002",
      "Binding boundary needs a slot",
      "Subgraph boundary '{0}' declares no slot signature",
      Category,
      DiagnosticSeverity.Error,
      isEnabledByDefault: true);

  private static readonly DiagnosticDescriptor DuplicateBoundary = new(
      DiagnosticIdPrefix + "003",
      "Binding boundary identity is declared twice",
      "Subgraph boundary '{0}' is declared more than once in definition '{1}'",
      Category,
      DiagnosticSeverity.Error,
      isEnabledByDefault: true);

  private static readonly DiagnosticDescriptor AmbiguousSignature = new(
      DiagnosticIdPrefix + "004",
      "Two binding boundaries share one signature",
      "Subgraph boundaries '{0}' and '{1}' both expose '{2}', so no call can select between them",
      Category,
      DiagnosticSeverity.Error,
      isEnabledByDefault: true);

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
      ImmutableArray.Create(
          MissingDefinitionId, EmptyBoundary, DuplicateBoundary, AmbiguousSignature);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    if (context is null)
    {
      throw new ArgumentNullException(nameof(context));
    }

    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSyntaxNodeAction(AnalyzeClass, Microsoft.CodeAnalysis.CSharp.SyntaxKind.ClassDeclaration);
  }

  private static void AnalyzeClass(SyntaxNodeAnalysisContext context)
  {
    ClassDeclarationSyntax type = (ClassDeclarationSyntax)context.Node;

    AttributeSyntax? definition = null;
    List<AttributeSyntax> boundaries = [];

    foreach (AttributeListSyntax list in type.AttributeLists)
    {
      foreach (AttributeSyntax attribute in list.Attributes)
      {
        string name = SimpleName(attribute.Name);
        if (string.Equals(name, DefinitionAttribute, StringComparison.Ordinal))
        {
          definition = attribute;
        }
        else if (string.Equals(name, BoundaryAttribute, StringComparison.Ordinal))
        {
          boundaries.Add(attribute);
        }
      }
    }

    if (definition is null)
    {
      return;
    }

    List<string> definitionArguments = Arguments(definition);
    string id = definitionArguments.Count == 0 ? string.Empty : definitionArguments[0];

    if (id.Trim().Length == 0)
    {
      context.ReportDiagnostic(Diagnostic.Create(
          MissingDefinitionId, definition.GetLocation(), type.Identifier.Text));
      return;
    }

    List<string> ids = [];
    List<string> signatures = [];

    foreach (AttributeSyntax boundary in boundaries)
    {
      List<string> arguments = Arguments(boundary);
      string boundaryId = arguments.Count == 0 ? string.Empty : arguments[0];

      List<string> slots = [];
      for (int index = 1; index < arguments.Count; index++)
      {
        slots.Add(arguments[index].Trim());
      }

      if (slots.Count == 0)
      {
        context.ReportDiagnostic(
            Diagnostic.Create(EmptyBoundary, boundary.GetLocation(), boundaryId));
        continue;
      }

      if (ids.Contains(boundaryId))
      {
        context.ReportDiagnostic(
            Diagnostic.Create(DuplicateBoundary, boundary.GetLocation(), boundaryId, id));
        continue;
      }

      slots.Sort(StringComparer.Ordinal);
      string signature = string.Join(",", slots);

      int existing = signatures.IndexOf(signature);
      if (existing >= 0)
      {
        context.ReportDiagnostic(Diagnostic.Create(
            AmbiguousSignature,
            boundary.GetLocation(),
            ids[existing],
            boundaryId,
            "{" + signature + "}"));
        continue;
      }

      ids.Add(boundaryId);
      signatures.Add(signature);
    }
  }

  private static string SimpleName(NameSyntax name) => name switch
  {
    IdentifierNameSyntax identifier => identifier.Identifier.Text,
    QualifiedNameSyntax qualified => SimpleName(qualified.Right),
    AliasQualifiedNameSyntax alias => SimpleName(alias.Name),
    _ => name.ToString(),
  };

  private static List<string> Arguments(AttributeSyntax attribute)
  {
    List<string> values = [];
    AttributeArgumentListSyntax? list = attribute.ArgumentList;
    if (list is null)
    {
      return values;
    }

    foreach (AttributeArgumentSyntax argument in list.Arguments)
    {
      if (argument.NameEquals is not null)
      {
        continue;
      }

      if (argument.Expression is LiteralExpressionSyntax literal &&
          literal.Token.Value is string text)
      {
        values.Add(text);
      }
      else
      {
        values.Add(argument.Expression.ToString());
      }
    }

    return values;
  }
}
