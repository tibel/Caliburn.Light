using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Caliburn.Light.SourceGeneration;

internal static class ObservablePropertySourceEmitter
{
    private static readonly SymbolDisplayFormat PropertyTypeFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions |
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static string GetPropertyTypeName(ITypeSymbol type)
    {
        return type.ToDisplayString(PropertyTypeFormat);
    }

    public static string BuildSource(
        INamedTypeSymbol containingType,
        ImmutableArray<ClassDeclarationSyntax> declarationChain,
        ImmutableArray<ObservablePropertyEmission> properties)
    {
        var source = new StringBuilder();
        source.AppendLine("#nullable enable");

        var namespaceName = GetNamespaceName(containingType.ContainingNamespace);
        if (!containingType.ContainingNamespace.IsGlobalNamespace)
        {
            source.Append("namespace ").Append(namespaceName).AppendLine();
            source.AppendLine("{");
        }

        var indent = containingType.ContainingNamespace.IsGlobalNamespace ? string.Empty : "    ";
        foreach (var declaration in declarationChain)
        {
            source.Append(indent)
                .Append(string.Join(" ", declaration.Modifiers.Select(modifier => modifier.Text)))
                .Append(' ')
                .Append(declaration.Keyword.Text)
                .Append(' ')
                .Append(declaration.Identifier.Text)
                .Append(declaration.TypeParameterList?.ToString())
                .AppendLine();

            foreach (var constraintClause in declaration.ConstraintClauses)
                source.Append(indent).Append(constraintClause.ToString()).AppendLine();

            source.Append(indent).AppendLine("{");
            indent += "    ";
        }

        foreach (var property in properties)
        {
            source.Append(indent)
                .Append("public ")
                .Append(property.TypeName)
                .Append(' ')
                .Append(property.PropertyName)
                .AppendLine();
            source.Append(indent).AppendLine("{");
            source.Append(indent).Append("    get => ")
                .Append(property.FieldName)
                .AppendLine(";");
            source.Append(indent).AppendLine("    set");
            source.Append(indent).AppendLine("    {");
            if (property.DependentPropertyNames.IsEmpty)
            {
                source.Append(indent).Append("        SetProperty(ref ")
                    .Append(property.FieldName)
                    .AppendLine(", value);");
            }
            else
            {
                source.Append(indent).Append("        if (SetProperty(ref ")
                    .Append(property.FieldName)
                    .AppendLine(", value))");
                source.Append(indent).AppendLine("        {");

                foreach (var dependentPropertyName in property.DependentPropertyNames)
                {
                    source.Append(indent).Append("            RaisePropertyChanged(")
                        .Append(SymbolDisplay.FormatLiteral(dependentPropertyName, quote: true))
                        .AppendLine(");");
                }

                source.Append(indent).AppendLine("        }");
            }

            source.Append(indent).AppendLine("    }");
            source.Append(indent).AppendLine("}");
        }

        for (var i = declarationChain.Length - 1; i >= 0; i--)
        {
            indent = indent.Substring(0, indent.Length - 4);
            source.Append(indent).AppendLine("}");
        }

        if (!containingType.ContainingNamespace.IsGlobalNamespace)
            source.AppendLine("}");

        return source.ToString();
    }

    public static string GetHintName(INamedTypeSymbol containingType)
    {
        var fullName = containingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var hintName = new StringBuilder(fullName.Length);
        foreach (var character in fullName)
            hintName.Append(char.IsLetterOrDigit(character) ? character : '_');

        using var sha256 = SHA256.Create();
        var hash = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(fullName)), 0, 8)
            .Replace("-", string.Empty);
        return hintName.Append('_').Append(hash).Append(".ObservableProperties.g.cs").ToString();
    }

    private static string GetNamespaceName(INamespaceSymbol namespaceSymbol)
    {
        var namespaceParts = new Stack<string>();
        for (var current = namespaceSymbol; !current.IsGlobalNamespace; current = current.ContainingNamespace)
        {
            var name = current.Name;
            if (SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ||
                SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None)
            {
                name = "@" + name;
            }

            namespaceParts.Push(name);
        }

        return string.Join(".", namespaceParts);
    }
}

internal sealed class ObservablePropertyEmission
{
    public ObservablePropertyEmission(
        string fieldName,
        string propertyName,
        string typeName,
        ImmutableArray<string> dependentPropertyNames)
    {
        FieldName = fieldName;
        PropertyName = propertyName;
        TypeName = typeName;
        DependentPropertyNames = dependentPropertyNames;
    }

    public string FieldName { get; }
    public string PropertyName { get; }
    public string TypeName { get; }
    public ImmutableArray<string> DependentPropertyNames { get; }
}
