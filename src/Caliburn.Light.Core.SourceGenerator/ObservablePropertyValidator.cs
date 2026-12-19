using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Caliburn.Light.SourceGeneration.ObservablePropertyDiagnostics;

namespace Caliburn.Light.SourceGeneration;

internal static class ObservablePropertyValidator
{
    public static ObservablePropertyValidationResult Validate(
        INamedTypeSymbol containingType,
        ImmutableArray<FieldCandidate> candidates,
        ObservablePropertyTypeIndex typeIndex)
    {
        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        if (!TryGetDeclarationChain(containingType, out var declarationChain) ||
            !IsBindableObject(containingType, typeIndex.BindableObjectType))
        {
            foreach (var candidate in candidates)
            {
                diagnostics.Add(Diagnostic.Create(
                    UnsupportedContainingType,
                    candidate.Location,
                    candidate.Field.Name));
            }

            return new ObservablePropertyValidationResult(
                ImmutableArray<ClassDeclarationSyntax>.Empty,
                ImmutableArray<PropertyCandidate>.Empty,
                diagnostics.ToImmutable());
        }

        var validCandidates = GetValidPropertyCandidates(containingType, candidates, diagnostics);
        foreach (var property in validCandidates)
        {
            foreach (var dependentPropertyName in property.Candidate.DependentPropertyNames)
            {
                if (!HasDependentProperty(containingType, dependentPropertyName, typeIndex))
                {
                    diagnostics.Add(Diagnostic.Create(
                        UnknownDependentProperty,
                        property.Candidate.Location,
                        dependentPropertyName,
                        property.Candidate.Field.Name));
                }
            }

            var inheritedMember = FindInheritedMember(containingType, property.PropertyName);
            if (inheritedMember is not null)
            {
                diagnostics.Add(Diagnostic.Create(
                    InheritedMemberCollision,
                    property.Candidate.Location,
                    property.PropertyName,
                    inheritedMember.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)));
            }
        }

        return new ObservablePropertyValidationResult(
            declarationChain,
            validCandidates.ToImmutableArray(),
            diagnostics.ToImmutable());
    }

    public static List<PropertyCandidate> GetValidPropertyCandidates(
        INamedTypeSymbol containingType,
        IEnumerable<FieldCandidate> candidates,
        ImmutableArray<Diagnostic>.Builder? diagnostics)
    {
        var validCandidates = new List<PropertyCandidate>();
        foreach (var candidate in candidates)
        {
            if (!IsValidBackingField(candidate.Field))
            {
                diagnostics?.Add(Diagnostic.Create(
                    InvalidBackingField,
                    candidate.Location,
                    candidate.Field.Name));
                continue;
            }

            var propertyName = GetPropertyName(candidate.Field.Name);
            if (propertyName is null || !SyntaxFacts.IsValidIdentifier(propertyName))
            {
                diagnostics?.Add(Diagnostic.Create(
                    InvalidPropertyName,
                    candidate.Location,
                    candidate.Field.Name));
                continue;
            }

            if (candidate.HasInvalidDependentPropertyName)
            {
                diagnostics?.Add(Diagnostic.Create(
                    InvalidDependentPropertyName,
                    candidate.Location,
                    candidate.Field.Name));
                continue;
            }

            if (HasLessAccessibleFieldType(containingType, candidate.Field.Type))
            {
                diagnostics?.Add(Diagnostic.Create(
                    InaccessiblePropertyType,
                    candidate.Location,
                    candidate.Field.Name,
                    candidate.Field.Type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                    propertyName));
                continue;
            }

            validCandidates.Add(new PropertyCandidate(candidate, propertyName));
        }

        var duplicateNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var propertyGroup in validCandidates.GroupBy(
                     candidate => candidate.PropertyName,
                     StringComparer.Ordinal))
        {
            if (propertyGroup.Count() <= 1 && !containingType.GetMembers(propertyGroup.Key).Any())
                continue;

            duplicateNames.Add(propertyGroup.Key);
            foreach (var property in propertyGroup)
            {
                diagnostics?.Add(Diagnostic.Create(
                    DuplicatePropertyName,
                    property.Candidate.Location,
                    property.PropertyName));
            }
        }

        validCandidates.RemoveAll(candidate => duplicateNames.Contains(candidate.PropertyName));
        return validCandidates;
    }

    public static bool TryGetDeclarationChain(
        INamedTypeSymbol containingType,
        out ImmutableArray<ClassDeclarationSyntax> declarationChain)
    {
        var typeDeclaration = containingType.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .OfType<ClassDeclarationSyntax>()
            .FirstOrDefault();

        if (typeDeclaration is null)
        {
            declarationChain = ImmutableArray<ClassDeclarationSyntax>.Empty;
            return false;
        }

        var typeDeclarations = typeDeclaration.Ancestors()
            .OfType<TypeDeclarationSyntax>()
            .Reverse()
            .Append(typeDeclaration)
            .ToArray();

        if (typeDeclarations.Any(declaration =>
                declaration is not ClassDeclarationSyntax classDeclaration ||
                !classDeclaration.Modifiers.Any(SyntaxKind.PartialKeyword) ||
                classDeclaration.Modifiers.Any(SyntaxKind.FileKeyword)))
        {
            declarationChain = ImmutableArray<ClassDeclarationSyntax>.Empty;
            return false;
        }

        var chain = typeDeclarations.Cast<ClassDeclarationSyntax>().ToImmutableArray();
        foreach (var syntaxReference in containingType.DeclaringSyntaxReferences)
        {
            if (syntaxReference.GetSyntax() is not ClassDeclarationSyntax partialDeclaration ||
                !partialDeclaration.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                declarationChain = ImmutableArray<ClassDeclarationSyntax>.Empty;
                return false;
            }
        }

        declarationChain = chain;
        return true;
    }

    public static bool IsBindableObject(
        INamedTypeSymbol containingType,
        INamedTypeSymbol? bindableObjectType)
    {
        if (bindableObjectType is null)
            return false;

        for (var current = containingType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, bindableObjectType))
                return true;
        }

        return false;
    }

    private static bool HasDependentProperty(
        INamedTypeSymbol containingType,
        string propertyName,
        ObservablePropertyTypeIndex typeIndex)
    {
        for (var current = containingType; current is not null; current = current.BaseType)
        {
            if (typeIndex.GetPropertyNames(current).Contains(propertyName))
                return true;
        }

        foreach (var candidateType in typeIndex.GetDerivedTypes(containingType))
        {
            if (candidateType.PropertyNames.Contains(propertyName))
                return true;
        }

        return false;
    }

    private static ISymbol? FindInheritedMember(INamedTypeSymbol containingType, string memberName)
    {
        for (var current = containingType.BaseType; current is not null; current = current.BaseType)
        {
            var member = current.GetMembers(memberName)
                .FirstOrDefault(candidate => IsAccessibleInheritedMember(candidate, containingType));
            if (member is not null)
                return member;
        }

        return null;
    }

    private static bool IsAccessibleInheritedMember(ISymbol member, INamedTypeSymbol containingType)
    {
        return member.DeclaredAccessibility switch
        {
            Accessibility.Public or
            Accessibility.Protected or
            Accessibility.ProtectedOrInternal => true,
            Accessibility.Internal or
            Accessibility.ProtectedAndInternal =>
                SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, containingType.ContainingAssembly),
            _ => false,
        };
    }

    private static bool IsValidBackingField(IFieldSymbol field)
    {
        return field.DeclaredAccessibility == Accessibility.Private &&
               !field.IsStatic &&
               !field.IsReadOnly &&
               !field.IsConst &&
               !field.IsVolatile;
    }

    private static bool HasLessAccessibleFieldType(
        INamedTypeSymbol containingType,
        ITypeSymbol fieldType)
    {
        var propertyDomain = GetAccessibilityDomain(containingType);
        var fieldTypeDomain = GetAccessibilityDomain(fieldType, propertyDomain);
        return (propertyDomain & ~fieldTypeDomain) != 0;
    }

    private static AccessibilityDomain GetAccessibilityDomain(INamedTypeSymbol type)
    {
        var domain = AccessibilityDomain.Public;
        for (var current = type; current is not null; current = current.ContainingType)
            domain &= GetAccessibilityDomain(current.DeclaredAccessibility);

        return domain;
    }

    private static AccessibilityDomain GetAccessibilityDomain(
        ITypeSymbol type,
        AccessibilityDomain typeParameterDomain)
    {
        switch (type)
        {
            case IArrayTypeSymbol arrayType:
                return GetAccessibilityDomain(arrayType.ElementType, typeParameterDomain);
            case IPointerTypeSymbol pointerType:
                return GetAccessibilityDomain(pointerType.PointedAtType, typeParameterDomain);
            case IFunctionPointerTypeSymbol functionPointerType:
            {
                var domain = GetAccessibilityDomain(
                    functionPointerType.Signature.ReturnType,
                    typeParameterDomain);
                foreach (var parameter in functionPointerType.Signature.Parameters)
                    domain &= GetAccessibilityDomain(parameter.Type, typeParameterDomain);
                return domain;
            }
            case ITypeParameterSymbol:
                return typeParameterDomain;
            case INamedTypeSymbol namedType:
            {
                var domain = AccessibilityDomain.Public;
                for (var current = namedType; current is not null; current = current.ContainingType)
                {
                    domain &= GetAccessibilityDomain(current.DeclaredAccessibility);

                    foreach (var typeArgument in current.TypeArguments)
                        domain &= GetAccessibilityDomain(typeArgument, typeParameterDomain);
                }

                return domain;
            }
            default:
                return AccessibilityDomain.Public;
        }
    }

    private static AccessibilityDomain GetAccessibilityDomain(Accessibility accessibility)
    {
        return accessibility switch
        {
            Accessibility.Public => AccessibilityDomain.Public,
            Accessibility.Internal => AccessibilityDomain.Internal,
            Accessibility.Protected => AccessibilityDomain.Protected,
            Accessibility.ProtectedOrInternal => AccessibilityDomain.ProtectedOrInternal,
            Accessibility.ProtectedAndInternal => AccessibilityDomain.ProtectedAndInternal,
            Accessibility.Private => AccessibilityDomain.Private,
            _ => AccessibilityDomain.Public,
        };
    }

    private static string? GetPropertyName(string fieldName)
    {
        var name = fieldName.StartsWith("_", StringComparison.Ordinal)
            ? fieldName.Substring(1)
            : fieldName;
        if (name.Length == 0)
            return null;

        return char.ToUpperInvariant(name[0]) + name.Substring(1);
    }

    [Flags]
    private enum AccessibilityDomain
    {
        ContainingType = 1,
        SameAssemblyNonDerived = 2,
        SameAssemblyDerived = 4,
        ExternalDerived = 8,
        ExternalUnrelated = 16,
        Public = ContainingType | SameAssemblyNonDerived | SameAssemblyDerived | ExternalDerived | ExternalUnrelated,
        Internal = ContainingType | SameAssemblyNonDerived | SameAssemblyDerived,
        Protected = ContainingType | SameAssemblyDerived | ExternalDerived,
        ProtectedOrInternal = ContainingType | SameAssemblyNonDerived | SameAssemblyDerived | ExternalDerived,
        ProtectedAndInternal = ContainingType | SameAssemblyDerived,
        Private = ContainingType,
    }
}

internal sealed class ObservablePropertyValidationResult
{
    public ObservablePropertyValidationResult(
        ImmutableArray<ClassDeclarationSyntax> declarationChain,
        ImmutableArray<PropertyCandidate> properties,
        ImmutableArray<Diagnostic> diagnostics)
    {
        DeclarationChain = declarationChain;
        Properties = properties;
        Diagnostics = diagnostics;
    }

    public ImmutableArray<ClassDeclarationSyntax> DeclarationChain { get; }
    public ImmutableArray<PropertyCandidate> Properties { get; }
    public ImmutableArray<Diagnostic> Diagnostics { get; }
}
