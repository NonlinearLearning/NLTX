using System;
using System.IO;
using System.Linq;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

// 固定第 3 步的编译期检查（验证类型：contract）。
//
// 固定三件事：
// 1. 两个边界拥有同一份槽位签名时，C# 编译产生可定位的 ECSB004 错误；
// 2. 重复的边界身份、空签名、空定义 id 各产生自己的错误码；
// 3. 合法声明不产生任何诊断——分析器不能把正确代码也拦下来。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

static string AnalyzerPath()
{
  string self = typeof(Program).Assembly.Location;
  string directory = Path.GetDirectoryName(self) ?? ".";
  string candidate = Path.Combine(
      directory, "NSSLC.Infrastructure.Scheduling.Binding.Analyzer.dll");
  if (File.Exists(candidate))
  {
    return candidate;
  }

  throw new FileNotFoundException("analyzer assembly not found next to the test binary", candidate);
}

static Diagnostic[] Compile(string source)
{
  CSharpParseOptions parseOptions = new(LanguageVersion.Preview);
  SyntaxTree tree = CSharpSyntaxTree.ParseText(source, parseOptions);

  // 源码里的 SubgraphDefinition/SubgraphBoundary 特性活在被分析的程序集里，必须一起引用，
  // 否则语义模型认不出这些特性，分析器就会静默地什么都不报。
  MetadataReference[] references =
  [
    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
    MetadataReference.CreateFromFile(typeof(System.Attribute).Assembly.Location),
    MetadataReference.CreateFromFile(AnalyzerPath()),
  ];

  CSharpCompilation compilation = CSharpCompilation.Create(
      "binding-under-analysis",
      [tree],
      references,
      new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

  AnalyzerFileReference reference =
      new(AnalyzerPath(), new AnalyzerAssemblyLoader());
  ImmutableArray<DiagnosticAnalyzer> analyzers = reference.GetAnalyzers(LanguageNames.CSharp);
  CompilationWithAnalyzers analyzed = compilation.WithAnalyzers(analyzers);
  return [.. analyzed.GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult()];
}

string ambiguous = @"
using NSSLC.Infrastructure.Scheduling.Binding.Analyzer;

[SubgraphDefinition(""ambiguous"")]
[SubgraphBoundary(""S_ab"", ""a"", ""b"")]
[SubgraphBoundary(""S_ab2"", ""b"", ""a"")]
public sealed class AmbiguousDefinition { }
";

Diagnostic[] ambiguousDiagnostics = Compile(ambiguous);Check(
    "C01 同签名多边界在编译期报 ECSB004",
    ambiguousDiagnostics.Any(d => d.Id == "ECSB004" && d.Severity == DiagnosticSeverity.Error),
    "ids=" + string.Join(",", ambiguousDiagnostics.Select(d => d.Id)));

Check(
    "C02 诊断定位到源码行",
    ambiguousDiagnostics.Any(d => d.Id == "ECSB004") &&
    ambiguousDiagnostics
        .Where(d => d.Id == "ECSB004")
        .All(d => d.Location != Location.None &&
                  d.Location.GetLineSpan().StartLinePosition.Line >= 0),
    "located");

string duplicate = @"
using NSSLC.Infrastructure.Scheduling.Binding.Analyzer;

[SubgraphDefinition(""duplicate"")]
[SubgraphBoundary(""S_a"", ""a"")]
[SubgraphBoundary(""S_a"", ""b"")]
public sealed class DuplicateDefinition { }
";

Check(
    "C03 重复边界身份报 ECSB003",
    Compile(duplicate).Any(d => d.Id == "ECSB003"),
    "ECSB003");

string empty = @"
using NSSLC.Infrastructure.Scheduling.Binding.Analyzer;

[SubgraphDefinition(""empty"")]
[SubgraphBoundary(""S_empty"")]
public sealed class EmptyBoundaryDefinition { }
";

Check(
    "C04 空签名报 ECSB002",
    Compile(empty).Any(d => d.Id == "ECSB002"),
    "ECSB002");

string noId = @"
using NSSLC.Infrastructure.Scheduling.Binding.Analyzer;

[SubgraphDefinition(""  "")]
[SubgraphBoundary(""S_a"", ""a"")]
public sealed class NoIdDefinition { }
";

Check(
    "C05 空定义 id 报 ECSB001",
    Compile(noId).Any(d => d.Id == "ECSB001"),
    "ECSB001");

string valid = @"
using NSSLC.Infrastructure.Scheduling.Binding.Analyzer;

[SubgraphDefinition(""valid"")]
[SubgraphBoundary(""S_a"", ""a"")]
[SubgraphBoundary(""S_ab"", ""a"", ""b"")]
public sealed class ValidDefinition { }
";

Check(
    "C06 合法声明不产生诊断",
    Compile(valid).Length == 0,
    "no diagnostics");

Console.WriteLine();
Console.WriteLine(failures == 0
    ? "RESULT PASS: 6 checks, 0 failures"
    : "RESULT FAIL: " + failures + " failure(s)");
return failures == 0 ? 0 : 1;

/// <summary>Minimal assembly loader the analyzer file reference needs.</summary>
internal sealed class AnalyzerAssemblyLoader : IAnalyzerAssemblyLoader
{
  public void AddDependencyLocation(string fullPath)
  {
  }

  public System.Reflection.Assembly LoadFromPath(string fullPath) =>
      System.Reflection.Assembly.LoadFrom(fullPath);
}
