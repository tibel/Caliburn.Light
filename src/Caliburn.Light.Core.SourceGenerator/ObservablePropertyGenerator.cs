using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Caliburn.Light.SourceGeneration.ObservablePropertyDiagnostics;

namespace Caliburn.Light.SourceGeneration;

/// <summary>
/// Generates observable properties for annotated backing fields.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ObservablePropertyGenerator : IIncrementalGenerator
{
    private const string ObservablePropertyAttributeName = "Caliburn.Light.ObservablePropertyAttribute";
    private const string NotifyPropertyChangedForAttributeName = "Caliburn.Light.NotifyPropertyChangedForAttribute";

    /// <summary>
    /// Registers the observable-property generation pipeline.
    /// </summary>
    /// <param name="context">The initialization context.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var fields = context.SyntaxProvider.ForAttributeWithMetadataName(
            ObservablePropertyAttributeName,
            static (node, _) => node is VariableDeclaratorSyntax,
            static (attributeContext, _) => CreateCandidate(attributeContext))
            .WithComparer(FieldCandidateComparer.Instance)
            .WithTrackingName("ObservablePropertyFields");

        var dependentFields = context.SyntaxProvider.ForAttributeWithMetadataName(
            NotifyPropertyChangedForAttributeName,
            static (node, _) => node is VariableDeclaratorSyntax,
            static (attributeContext, _) =>
            {
                var field = (IFieldSymbol)attributeContext.TargetSymbol;
                return new DependentFieldCandidate(
                    field.Name,
                    field.GetAttributes().Any(attribute =>
                        attribute.AttributeClass?.ToDisplayString() == ObservablePropertyAttributeName),
                    attributeContext.TargetNode.GetLocation());
            })
            .WithComparer(DependentFieldCandidateComparer.Instance)
            .WithTrackingName("DependentPropertyFields");

        var bindableTypeDeclarations = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
                static (syntaxContext, _) => CreateDerivedTypeInfo(syntaxContext))
            .SelectMany(static (typeInfo, _) => typeInfo is null
                ? ImmutableArray<ObservablePropertyTypeInfo>.Empty
                : ImmutableArray.Create(typeInfo))
            .WithComparer(ObservablePropertyTypeInfoComparer.Instance)
            .WithTrackingName("BindableTypeDeclarations");
        var bindableObjectType = context.CompilationProvider
            .Select(static (compilation, _) => compilation.GetTypeByMetadataName("Caliburn.Light.BindableObject"))
            .WithComparer(SymbolEqualityComparer.Default)
            .WithTrackingName("BindableObjectType");

        context.RegisterSourceOutput(dependentFields,
            static (productionContext, candidates) =>
                ReportUnusedDependentAttribute(productionContext, candidates));

        var compilationTypeIndex = bindableTypeDeclarations.Collect().Combine(bindableObjectType)
            .Select(static (input, _) => ObservablePropertyTypeIndex.Create(input.Left, input.Right))
            .WithComparer(ObservablePropertyTypeIndexComparer.Instance)
            .WithTrackingName("CompilationTypeIndex");
        var typeCandidates = fields.Collect()
            .SelectMany(static (candidates, _) => GroupCandidatesByType(candidates))
            .WithComparer(TypeCandidateComparer.Instance)
            .WithTrackingName("ObservablePropertyTypes");
        var generatedTypes = typeCandidates.Combine(compilationTypeIndex)
            .Select(static (input, _) => GenerateForType(input.Left, input.Right))
            .WithComparer(GeneratedTypeOutputComparer.Instance)
            .WithTrackingName("GeneratedTypeOutputs");
        context.RegisterSourceOutput(generatedTypes, static (productionContext, generatedType) =>
        {
            foreach (var diagnostic in generatedType.Diagnostics)
                productionContext.ReportDiagnostic(diagnostic);

            if (generatedType.Source is not null)
            {
                productionContext.AddSource(
                    generatedType.HintName!,
                    SourceText.From(generatedType.Source, Encoding.UTF8));
            }
        });
    }

    private static FieldCandidate CreateCandidate(GeneratorAttributeSyntaxContext context)
    {
        return CreateFieldCandidate(
            (IFieldSymbol)context.TargetSymbol,
            context.TargetNode.GetLocation());
    }

    private static FieldCandidate CreateFieldCandidate(IFieldSymbol field, Location location)
    {
        var dependentPropertyNames = ImmutableArray.CreateBuilder<string>();
        var invalidDependentPropertyName = false;

        foreach (var attribute in field.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != NotifyPropertyChangedForAttributeName)
                continue;

            if (attribute.ConstructorArguments.Length != 1 ||
                attribute.ConstructorArguments[0].Value is not string propertyName ||
                string.IsNullOrWhiteSpace(propertyName))
            {
                invalidDependentPropertyName = true;
                continue;
            }

            if (!dependentPropertyNames.Contains(propertyName, StringComparer.Ordinal))
                dependentPropertyNames.Add(propertyName);
        }

        return new FieldCandidate(field, location,
            dependentPropertyNames.ToImmutable(), invalidDependentPropertyName);
    }

    private static ImmutableArray<TypeCandidate> GroupCandidatesByType(
        ImmutableArray<FieldCandidate> candidates)
    {
        return candidates
            .GroupBy(candidate => ObservablePropertyTypeIndex.GetTypeKey(candidate.Field.ContainingType), StringComparer.Ordinal)
            .Select(group => new TypeCandidate(
                group.First().Field.ContainingType,
                group.OrderBy(candidate => candidate.Field.Name, StringComparer.Ordinal).ToImmutableArray()))
            .OrderBy(typeCandidate => ObservablePropertyTypeIndex.GetTypeKey(typeCandidate.Type), StringComparer.Ordinal)
            .ToImmutableArray();
    }

    private static GeneratedTypeOutput GenerateForType(
        TypeCandidate typeCandidate,
        ObservablePropertyTypeIndex compilationTypeIndex)
    {
        var containingType = typeCandidate.Type;
        var validation = ObservablePropertyValidator.Validate(
            containingType,
            typeCandidate.Candidates,
            compilationTypeIndex);
        if (validation.Properties.IsEmpty)
            return new GeneratedTypeOutput(containingType, validation.Diagnostics, null);

        var properties = validation.Properties
            .Select(property => new ObservablePropertyEmission(
                property.Candidate.Field.Name,
                property.PropertyName,
                ObservablePropertySourceEmitter.GetPropertyTypeName(property.Candidate.Field.Type),
                property.Candidate.DependentPropertyNames))
            .ToImmutableArray();
        var source = ObservablePropertySourceEmitter.BuildSource(
            containingType,
            validation.DeclarationChain,
            properties);
        return new GeneratedTypeOutput(containingType, validation.Diagnostics, source);
    }

    private static void ReportUnusedDependentAttribute(
        SourceProductionContext context,
        DependentFieldCandidate candidate)
    {
        if (candidate.HasObservableProperty)
            return;

        context.ReportDiagnostic(Diagnostic.Create(
            DependentPropertyRequiresObservableProperty,
            candidate.Location,
            candidate.FieldName));
    }

    private static ObservablePropertyTypeInfo? CreateDerivedTypeInfo(GeneratorSyntaxContext context)
    {
        var type = (INamedTypeSymbol?)context.SemanticModel.GetDeclaredSymbol(context.Node);
        if (type is null ||
            !ObservablePropertyValidator.IsBindableObject(
                type,
                context.SemanticModel.Compilation.GetTypeByMetadataName("Caliburn.Light.BindableObject")))
        {
            return null;
        }

        var propertyNames = new HashSet<string>(
            type.GetMembers().OfType<IPropertySymbol>().Select(property => property.Name),
            StringComparer.Ordinal);
        foreach (var @interface in type.AllInterfaces)
        {
            foreach (var property in @interface.GetMembers().OfType<IPropertySymbol>())
                propertyNames.Add(property.Name);
        }

        if (ObservablePropertyValidator.TryGetDeclarationChain(type, out _))
        {
            var candidates = type.GetMembers().OfType<IFieldSymbol>()
                .Where(field => field.GetAttributes().Any(attribute =>
                    attribute.AttributeClass?.ToDisplayString() == ObservablePropertyAttributeName))
                .Select(field => CreateFieldCandidate(
                    field,
                    field.Locations.FirstOrDefault() ?? Location.None));
            foreach (var candidate in ObservablePropertyValidator.GetValidPropertyCandidates(
                         type,
                         candidates,
                         diagnostics: null))
            {
                propertyNames.Add(candidate.PropertyName);
            }
        }

        var baseTypeKeys = ImmutableArray.CreateBuilder<string>();
        for (var baseType = type.BaseType;
             baseType is not null && baseType.SpecialType != SpecialType.System_Object;
             baseType = baseType.BaseType)
        {
            baseTypeKeys.Add(ObservablePropertyTypeIndex.GetTypeKey(baseType));
        }

        return new ObservablePropertyTypeInfo(
            ObservablePropertyTypeIndex.GetTypeKey(type),
            propertyNames.ToImmutableHashSet(StringComparer.Ordinal),
            baseTypeKeys.ToImmutable());
    }

    private sealed class TypeCandidate
    {
        public TypeCandidate(INamedTypeSymbol type, ImmutableArray<FieldCandidate> candidates)
        {
            Type = type;
            Candidates = candidates;
        }

        public INamedTypeSymbol Type { get; }
        public ImmutableArray<FieldCandidate> Candidates { get; }
    }

    private sealed class TypeCandidateComparer : IEqualityComparer<TypeCandidate>
    {
        public static readonly TypeCandidateComparer Instance = new();

        public bool Equals(TypeCandidate? x, TypeCandidate? y)
        {
            if (ReferenceEquals(x, y))
                return true;

            if (x is null ||
                y is null ||
                !SymbolEqualityComparer.Default.Equals(x.Type, y.Type) ||
                x.Candidates.Length != y.Candidates.Length)
            {
                return false;
            }

            for (var i = 0; i < x.Candidates.Length; i++)
            {
                if (!FieldCandidateComparer.AreEqual(x.Candidates[i], y.Candidates[i]))
                    return false;
            }

            return true;
        }

        public int GetHashCode(TypeCandidate obj)
        {
            unchecked
            {
                var hashCode = SymbolEqualityComparer.Default.GetHashCode(obj.Type);
                foreach (var candidate in obj.Candidates)
                {
                    hashCode = (hashCode * 31) + SymbolEqualityComparer.Default.GetHashCode(candidate.Field);
                    hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(candidate.Field.Name);
                    hashCode = (hashCode * 31) + candidate.Location.SourceSpan.GetHashCode();
                    hashCode = (hashCode * 31) +
                               StringComparer.Ordinal.GetHashCode(candidate.Location.SourceTree?.FilePath ?? string.Empty);
                    hashCode = (hashCode * 31) + (candidate.HasInvalidDependentPropertyName ? 1 : 0);
                    foreach (var propertyName in candidate.DependentPropertyNames)
                        hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(propertyName);
                }

                return hashCode;
            }
        }
    }

    private sealed class GeneratedTypeOutput
    {
        public GeneratedTypeOutput(
            INamedTypeSymbol type,
            ImmutableArray<Diagnostic> diagnostics,
            string? source)
        {
            TypeKey = ObservablePropertyTypeIndex.GetTypeKey(type);
            HintName = source is null ? null : ObservablePropertySourceEmitter.GetHintName(type);
            Diagnostics = diagnostics;
            Source = source;
        }

        public string TypeKey { get; }
        public string? HintName { get; }
        public ImmutableArray<Diagnostic> Diagnostics { get; }
        public string? Source { get; }
    }

    private sealed class GeneratedTypeOutputComparer : IEqualityComparer<GeneratedTypeOutput>
    {
        public static readonly GeneratedTypeOutputComparer Instance = new();

        public bool Equals(GeneratedTypeOutput? x, GeneratedTypeOutput? y)
        {
            if (ReferenceEquals(x, y))
                return true;

            if (x is null ||
                y is null ||
                x.TypeKey != y.TypeKey ||
                x.HintName != y.HintName ||
                x.Source != y.Source ||
                x.Diagnostics.Length != y.Diagnostics.Length)
            {
                return false;
            }

            for (var i = 0; i < x.Diagnostics.Length; i++)
            {
                if (x.Diagnostics[i].ToString() != y.Diagnostics[i].ToString())
                    return false;
            }

            return true;
        }

        public int GetHashCode(GeneratedTypeOutput obj)
        {
            unchecked
            {
                var hashCode = StringComparer.Ordinal.GetHashCode(obj.TypeKey);
                if (obj.HintName is not null)
                    hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(obj.HintName);
                if (obj.Source is not null)
                    hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(obj.Source);
                foreach (var diagnostic in obj.Diagnostics)
                    hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(diagnostic.ToString());

                return hashCode;
            }
        }
    }

    private sealed class DependentFieldCandidate
    {
        public DependentFieldCandidate(string fieldName, bool hasObservableProperty, Location location)
        {
            FieldName = fieldName;
            HasObservableProperty = hasObservableProperty;
            Location = location;
        }

        public string FieldName { get; }
        public bool HasObservableProperty { get; }
        public Location Location { get; }
    }

    private sealed class DependentFieldCandidateComparer : IEqualityComparer<DependentFieldCandidate>
    {
        public static readonly DependentFieldCandidateComparer Instance = new();

        public bool Equals(DependentFieldCandidate? x, DependentFieldCandidate? y)
        {
            return ReferenceEquals(x, y) ||
                   (x is not null &&
                    y is not null &&
                   x.FieldName == y.FieldName &&
                   x.HasObservableProperty == y.HasObservableProperty &&
                    x.Location.SourceTree?.FilePath == y.Location.SourceTree?.FilePath &&
                    x.Location.SourceSpan == y.Location.SourceSpan);
        }

        public int GetHashCode(DependentFieldCandidate obj)
        {
            unchecked
            {
                var hashCode = StringComparer.Ordinal.GetHashCode(obj.FieldName);
                hashCode = (hashCode * 31) + (obj.HasObservableProperty ? 1 : 0);
                hashCode = (hashCode * 31) + obj.Location.SourceSpan.GetHashCode();
                return (hashCode * 31) +
                       StringComparer.Ordinal.GetHashCode(obj.Location.SourceTree?.FilePath ?? string.Empty);
            }
        }
    }

}
