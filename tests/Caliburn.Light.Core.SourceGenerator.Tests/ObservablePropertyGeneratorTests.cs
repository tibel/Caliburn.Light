using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Caliburn.Light;
using Caliburn.Light.SourceGeneration;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Caliburn.Light.Core.SourceGenerator.Tests;

public class ObservablePropertyGeneratorTests
{
    [Test]
    public async Task Generate_PrivateField_EmitsSetPropertyBackedProperty()
    {
        const string source = """
            using Caliburn.Light;

            public sealed partial class Person : BindableObject
            {
                [ObservableProperty]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);
        var generated = result.GeneratedSources.Single().SourceText.ToString();

        await Assert.That(generated.Contains("public string? Name") || generated.Contains("public global::System.String? Name")).IsTrue();
        await Assert.That(generated.Contains("get => _name;")).IsTrue();
        await Assert.That(generated.Contains("SetProperty(ref _name, value)")).IsTrue();
        await Assert.That(generated.Contains("if (SetProperty(ref _name, value))")).IsFalse();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_DependentProperty_EmitsNotificationAfterSuccessfulSet()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor(nameof(FullName))]
                private string? _name;

                public string? FullName => Name;
            }
            """;

        var result = RunGenerator(source);
        var generated = result.GeneratedSources.Single().SourceText.ToString();

        await Assert.That(generated.Contains("if (SetProperty(ref _name, value))")).IsTrue();
        await Assert.That(generated.Contains("RaisePropertyChanged(\"FullName\");")).IsTrue();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_AttributeOnMultipleDeclarators_GeneratesEachProperty()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                private int _firstName, _lastName;
            }
            """;

        var result = RunGenerator(source);
        var generated = result.GeneratedSources.Single().SourceText.ToString();

        await Assert.That(result.GeneratedSources.Count).IsEqualTo(1);
        await Assert.That(generated.Contains("public int FirstName")).IsTrue();
        await Assert.That(generated.Contains("public int LastName")).IsTrue();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_PartialTypeAcrossFiles_ResolvesDependentProperty()
    {
        const string backingFieldSource = """
            using Caliburn.Light;

            namespace GeneratorFixtures;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor(nameof(DisplayName))]
                private string? _name;
            }
            """;
        const string dependentPropertySource = """
            namespace GeneratorFixtures;

            public partial class Person
            {
                public string? DisplayName => Name;
            }
            """;

        var result = RunGenerator(new[] { backingFieldSource, dependentPropertySource });

        await Assert.That(result.GeneratedSources.Count).IsEqualTo(1);
        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic => diagnostic.Id == "CLG006")).IsFalse();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_LargeCompilation_ReportsTimingAndIncrementalSteps()
    {
        const int unrelatedTypeCount = 500;
        const int observableTypeCount = 100;
        const int measuredRunCount = 3;
        var source = new StringBuilder("using Caliburn.Light;\n");

        for (var i = 0; i < unrelatedTypeCount; i++)
            source.Append("public class Unrelated").Append(i).AppendLine(" { public int Value { get; set; } }");

        for (var i = 0; i < observableTypeCount; i++)
        {
            source.Append("public partial class Model").Append(i).AppendLine(" : BindableObject")
                .AppendLine("{")
                .AppendLine("    [ObservableProperty]")
                .Append("    [NotifyPropertyChangedFor(\"Missing").Append(i).AppendLine("\")]")
                .Append("    private int _value").Append(i).AppendLine(";")
                .AppendLine("}");
        }

        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CreateCompilation(new[] { source.ToString() }, parseOptions);
        var timings = new List<double>();
        GeneratorDriver? lastDriver = null;
        for (var i = 0; i <= measuredRunCount; i++)
        {
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                new[] { new ObservablePropertyGenerator().AsSourceGenerator() },
                parseOptions: parseOptions,
                driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));
            var stopwatch = Stopwatch.StartNew();
            driver = driver.RunGenerators(compilation);
            stopwatch.Stop();

            if (i > 0)
                timings.Add(stopwatch.Elapsed.TotalMilliseconds);

            lastDriver = driver;
        }

        var initialResult = lastDriver!.GetRunResult().Results.Single();
        await Assert.That(initialResult.GeneratedSources.Count).IsEqualTo(observableTypeCount);
        await Assert.That(initialResult.Diagnostics.Count(diagnostic => diagnostic.Id == "CLG006"))
            .IsEqualTo(observableTypeCount);

        var updatedCompilation = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("public class NewlyAddedUnrelated { }", parseOptions));
        var incrementalStopwatch = Stopwatch.StartNew();
        lastDriver = lastDriver.RunGenerators(updatedCompilation);
        incrementalStopwatch.Stop();

        var updatedResult = lastDriver.GetRunResult().Results.Single();
        await Assert.That(updatedResult.GeneratedSources.Count).IsEqualTo(observableTypeCount);
        await Assert.That(updatedResult.Diagnostics.Count(diagnostic => diagnostic.Id == "CLG006"))
            .IsEqualTo(observableTypeCount);
        var generatedTypeOutputs = updatedResult.TrackedSteps["GeneratedTypeOutputs"]
            .SelectMany(step => step.Outputs)
            .ToArray();
        await Assert.That(generatedTypeOutputs.Length).IsEqualTo(observableTypeCount);
        await Assert.That(generatedTypeOutputs.Count(output =>
                output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged))
            .IsEqualTo(observableTypeCount);

        var stepSummary = updatedResult.TrackedSteps
            .OrderBy(step => step.Key, StringComparer.Ordinal)
            .Select(step =>
            {
                var reasons = step.Value
                    .SelectMany(runStep => runStep.Outputs)
                    .GroupBy(output => output.Reason)
                    .OrderBy(group => group.Key)
                    .Select(group => $"{group.Key}={group.Count()}");
                return $"{step.Key}[{string.Join(", ", reasons)}]";
            });
        var report =
            $"Generator scale baseline: {unrelatedTypeCount} unrelated types, {observableTypeCount} observable types; " +
            $"initial median={timings.OrderBy(time => time).ElementAt(measuredRunCount / 2):F1} ms; " +
            $"unrelated-edit run={incrementalStopwatch.Elapsed.TotalMilliseconds:F1} ms; " +
            $"tracked steps: {string.Join(", ", stepSummary)}";
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(AppContext.BaseDirectory, "GeneratorScaleBaseline.txt"),
            report);
        Console.WriteLine(report);
    }

    [Test]
    public async Task Generate_NestedGenericType_EmitsCompilablePartialDeclarations()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Container<T>
            {
                public partial class Person : BindableObject
                {
                    [ObservableProperty]
                    private T? _value;
                }
            }
            """;

        var result = RunGenerator(source);
        var generated = result.GeneratedSources.Single().SourceText.ToString();

        await Assert.That(generated.Contains("partial class Container<T>")).IsTrue();
        await Assert.That(generated.Contains("partial class Person")).IsTrue();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_KeywordNamespace_EmitsEscapedNamespace()
    {
        const string source = """
            using Caliburn.Light;

            namespace @class
            {
                public partial class Person : BindableObject
                {
                    [ObservableProperty]
                    private string? _name;
                }
            }
            """;

        var result = RunGenerator(source);
        var generated = result.GeneratedSources.Single().SourceText.ToString();

        await Assert.That(generated.Contains("namespace @class")).IsTrue();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_SimilarlyNamedTypes_UsesDistinctHintNames()
    {
        const string source = """
            using Caliburn.Light;

            namespace A
            {
                public partial class B_C : BindableObject
                {
                    [ObservableProperty]
                    private string? _name;
                }
            }

            namespace A_B
            {
                public partial class C : BindableObject
                {
                    [ObservableProperty]
                    private string? _name;
                }
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratedSources.Count).IsEqualTo(2);
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_NonPartialClass_ReportsDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            public class Person : BindableObject
            {
                [ObservableProperty]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic => diagnostic.Id == "CLG001")).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task Generate_PublicField_ReportsDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                public string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic => diagnostic.Id == "CLG002")).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task Generate_VolatileField_ReportsInvalidBackingFieldDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                private volatile int _count;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic =>
            diagnostic.Id == "CLG002" && diagnostic.Severity == DiagnosticSeverity.Error)).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task Generate_LessAccessibleFieldType_ReportsDiagnosticAndSkipsProperty()
    {
        const string source = """
            using Caliburn.Light;
            using System.Collections.Generic;

            public partial class Person : BindableObject
            {
                private sealed class Payload
                {
                }

                [ObservableProperty]
                private List<Payload> _payload = new();
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic =>
            diagnostic.Id == "CLG009" && diagnostic.Severity == DiagnosticSeverity.Error)).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_FieldTypeAsAccessibleAsContainingType_GeneratesProperty()
    {
        const string source = """
            using Caliburn.Light;

            internal sealed class Payload
            {
            }

            internal partial class Person : BindableObject
            {
                [ObservableProperty]
                private Payload _payload = new();
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic =>
            diagnostic.Id == "CLG009")).IsFalse();
        await Assert.That(result.GeneratedSources.Count).IsEqualTo(1);
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_NonBindableObjectClass_ReportsDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person
            {
                [ObservableProperty]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic => diagnostic.Id == "CLG001")).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task Generate_FileLocalClass_ReportsDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            file partial class Person : BindableObject
            {
                [ObservableProperty]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic => diagnostic.Id == "CLG001")).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task Generate_InvalidFieldName_ReportsDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                private string? _1;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic => diagnostic.Id == "CLG003")).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task Generate_EmptyDependentPropertyName_ReportsDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor("")]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic => diagnostic.Id == "CLG005")).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task Generate_UnknownDependentProperty_ReportsWarningAndStillGenerates()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor("FullNmae")]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic =>
            diagnostic.Id == "CLG006" && diagnostic.Severity == DiagnosticSeverity.Warning)).IsTrue();
        await Assert.That(result.GeneratedSources.Count).IsEqualTo(1);
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_DependentPropertyOnDerivedType_DoesNotReportWarning()
    {
        const string source = """
            using Caliburn.Light;

            public partial class BasePerson : BindableObject
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor("FullName")]
                private string? _firstName;
            }

            public sealed class Person : BasePerson
            {
                public string? FullName => FirstName;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic =>
            diagnostic.Id == "CLG006")).IsFalse();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_RejectedObservableFields_AreNotIndexedAsKnownProperties()
    {
        const string source = """
            using Caliburn.Light;

            public partial class InaccessibleBase : BindableObject
            {
                private sealed class Payload { }

                [ObservableProperty]
                private Payload _items = new();
            }

            public partial class InaccessibleConsumer : InaccessibleBase
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor("Items")]
                private int _count;
            }

            public partial class InvalidAttributeBase : BindableObject
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor("")]
                private int _value;
            }

            public partial class InvalidAttributeConsumer : InvalidAttributeBase
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor("Value")]
                private int _count;
            }

            public partial class DuplicateBase : BindableObject
            {
                [ObservableProperty]
                private int _name;

                [ObservableProperty]
                private int name;
            }

            public partial class DuplicateConsumer : DuplicateBase
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor("Name")]
                private int _count;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Count(diagnostic => diagnostic.Id == "CLG006"))
            .IsEqualTo(3);
        await Assert.That(result.GeneratorDiagnostics.Count(diagnostic => diagnostic.Id == "CLG009"))
            .IsEqualTo(1);
        await Assert.That(result.GeneratorDiagnostics.Count(diagnostic => diagnostic.Id == "CLG005"))
            .IsEqualTo(1);
        await Assert.That(result.GeneratorDiagnostics.Count(diagnostic => diagnostic.Id == "CLG004"))
            .IsEqualTo(2);
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_IncrementalDerivedPropertyAddition_RemovesUnknownPropertyWarning()
    {
        const string source = """
            using Caliburn.Light;

            public partial class BasePerson : BindableObject
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor("FullName")]
                private string? _firstName;
            }

            public partial class Person : BasePerson
            {
            }
            """;

        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CreateCompilation(new[] { source }, parseOptions);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new ObservablePropertyGenerator().AsSourceGenerator() },
            parseOptions: parseOptions,
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
        await Assert.That(driver.GetRunResult().Results.Single().Diagnostics.Count(diagnostic =>
                diagnostic.Id == "CLG006"))
            .IsEqualTo(1);

        var updatedCompilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
            "public partial class Person { public string? FullName => FirstName; }",
            parseOptions));
        driver = driver.RunGeneratorsAndUpdateCompilation(updatedCompilation, out _, out _);

        await Assert.That(driver.GetRunResult().Results.Single().Diagnostics.Count(diagnostic =>
                diagnostic.Id == "CLG006"))
            .IsZero();
    }

    [Test]
    public async Task Generate_DependentAttributeWithoutObservableProperty_ReportsWarning()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [NotifyPropertyChangedFor("Name")]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic =>
            diagnostic.Id == "CLG007" && diagnostic.Severity == DiagnosticSeverity.Warning)).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_MultipleDependentAttributesWithoutObservableProperty_ReportsWarningOnce()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [NotifyPropertyChangedFor("Name")]
                [NotifyPropertyChangedFor("DisplayName")]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Count(diagnostic => diagnostic.Id == "CLG007"))
            .IsEqualTo(1);
    }

    [Test]
    public async Task Generate_InheritedMemberName_ReportsWarningAndStillGenerates()
    {
        const string source = """
            using Caliburn.Light;

            public abstract class BasePerson : BindableObject
            {
                public string? Name => null;
            }

            public partial class Person : BasePerson
            {
                [ObservableProperty]
                private string? _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic =>
            diagnostic.Id == "CLG008" && diagnostic.Severity == DiagnosticSeverity.Warning)).IsTrue();
        await Assert.That(result.GeneratedSources.Count).IsEqualTo(1);
        await Assert.That(result.CompilationDiagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task Generate_ExistingPropertyName_ReportsDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                private string? _name;

                public string? Name => _name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Any(diagnostic => diagnostic.Id == "CLG004")).IsTrue();
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task Generate_ConflictingPropertyNames_ReportsDiagnostic()
    {
        const string source = """
            using Caliburn.Light;

            public partial class Person : BindableObject
            {
                [ObservableProperty]
                private string? _name;

                [ObservableProperty]
                private string? _Name;
            }
            """;

        var result = RunGenerator(source);

        await Assert.That(result.GeneratorDiagnostics.Count(diagnostic => diagnostic.Id == "CLG004")).IsEqualTo(2);
        await Assert.That(result.GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task GeneratorDiagnostics_AreRecordedInUnshippedReleaseTracking()
    {
        var releaseTrackingPath = System.IO.Path.Combine(
            AppContext.BaseDirectory,
            "AnalyzerReleases.Unshipped.md");
        var trackedRules = System.IO.File.ReadAllLines(releaseTrackingPath)
            .Select(line => line.Split('|'))
            .Where(columns => columns.Length == 4 &&
                              columns[0].Trim().StartsWith("CLG", StringComparison.Ordinal))
            .ToDictionary(
                columns => columns[0].Trim(),
                columns => columns[2].Trim(),
                StringComparer.Ordinal);
        var descriptors = typeof(ObservablePropertyGenerator).Assembly
            .GetType("Caliburn.Light.SourceGeneration.ObservablePropertyDiagnostics", throwOnError: true)!
            .GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .Select(field => field.GetValue(null))
            .OfType<DiagnosticDescriptor>()
            .ToArray();
        var missingRules = descriptors
            .Where(descriptor => !trackedRules.ContainsKey(descriptor.Id))
            .Select(descriptor => descriptor.Id)
            .ToArray();
        var severityMismatches = descriptors
            .Where(descriptor =>
                trackedRules.TryGetValue(descriptor.Id, out var severity) &&
                severity != descriptor.DefaultSeverity.ToString())
            .Select(descriptor => descriptor.Id)
            .ToArray();

        await Assert.That(missingRules).IsEmpty();
        await Assert.That(severityMismatches).IsEmpty();
    }

    private static GeneratorTestResult RunGenerator(string source)
    {
        return RunGenerator(new[] { source });
    }

    private static GeneratorTestResult RunGenerator(IEnumerable<string> sources)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CreateCompilation(sources, parseOptions);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new ObservablePropertyGenerator().AsSourceGenerator() },
            parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updatedCompilation, out _);
        var runResult = driver.GetRunResult();

        return new GeneratorTestResult(
            runResult.Results.SelectMany(result => result.GeneratedSources).ToArray(),
            runResult.Diagnostics,
            updatedCompilation.GetDiagnostics());
    }

    private static CSharpCompilation CreateCompilation(
        IEnumerable<string> sources,
        CSharpParseOptions parseOptions)
    {
        var syntaxTrees = sources.Select(source => CSharpSyntaxTree.ParseText(source, parseOptions));
        var trustedPlatformAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
            ?? throw new InvalidOperationException("The runtime did not provide trusted platform assemblies.");
        var platformAssemblies = trustedPlatformAssemblies.Split(System.IO.Path.PathSeparator);
        var references = platformAssemblies
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(BindableObject).Assembly.Location))
            .ToArray();
        return CSharpCompilation.Create(
            "GeneratorTests",
            syntaxTrees,
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
    }

    private sealed class GeneratorTestResult
    {
        public GeneratorTestResult(
            IReadOnlyList<GeneratedSourceResult> generatedSources,
            IReadOnlyList<Diagnostic> generatorDiagnostics,
            IReadOnlyList<Diagnostic> compilationDiagnostics)
        {
            GeneratedSources = generatedSources;
            GeneratorDiagnostics = generatorDiagnostics;
            CompilationDiagnostics = compilationDiagnostics;
        }

        public IReadOnlyList<GeneratedSourceResult> GeneratedSources { get; }
        public IReadOnlyList<Diagnostic> GeneratorDiagnostics { get; }
        public IReadOnlyList<Diagnostic> CompilationDiagnostics { get; }
    }
}
