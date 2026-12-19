using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Caliburn.Light.SourceGeneration;

internal sealed class FieldCandidate
{
    public FieldCandidate(
        IFieldSymbol field,
        Location location,
        ImmutableArray<string> dependentPropertyNames,
        bool hasInvalidDependentPropertyName)
    {
        Field = field;
        Location = location;
        DependentPropertyNames = dependentPropertyNames;
        HasInvalidDependentPropertyName = hasInvalidDependentPropertyName;
    }

    public IFieldSymbol Field { get; }
    public Location Location { get; }
    public ImmutableArray<string> DependentPropertyNames { get; }
    public bool HasInvalidDependentPropertyName { get; }
}

internal sealed class FieldCandidateComparer : IEqualityComparer<FieldCandidate>
{
    public static readonly FieldCandidateComparer Instance = new();

    public bool Equals(FieldCandidate? x, FieldCandidate? y)
    {
        return ReferenceEquals(x, y) ||
               (x is not null && y is not null && AreEqual(x, y));
    }

    public int GetHashCode(FieldCandidate obj)
    {
        unchecked
        {
            var hashCode = SymbolEqualityComparer.Default.GetHashCode(obj.Field);
            hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(obj.Field.Name);
            hashCode = (hashCode * 31) + obj.Location.SourceSpan.GetHashCode();
            hashCode = (hashCode * 31) +
                       StringComparer.Ordinal.GetHashCode(obj.Location.SourceTree?.FilePath ?? string.Empty);
            hashCode = (hashCode * 31) + (obj.HasInvalidDependentPropertyName ? 1 : 0);
            foreach (var propertyName in obj.DependentPropertyNames)
                hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(propertyName);
            return hashCode;
        }
    }

    public static bool AreEqual(FieldCandidate x, FieldCandidate y)
    {
        return SymbolEqualityComparer.Default.Equals(x.Field, y.Field) &&
               x.Field.Name == y.Field.Name &&
               x.Field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
               y.Field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) &&
               x.Field.IsReadOnly == y.Field.IsReadOnly &&
               x.Field.IsVolatile == y.Field.IsVolatile &&
               x.Location.SourceTree?.FilePath == y.Location.SourceTree?.FilePath &&
               x.Location.SourceSpan == y.Location.SourceSpan &&
               x.HasInvalidDependentPropertyName == y.HasInvalidDependentPropertyName &&
               x.DependentPropertyNames.SequenceEqual(y.DependentPropertyNames, StringComparer.Ordinal);
    }
}

internal sealed class PropertyCandidate
{
    public PropertyCandidate(FieldCandidate candidate, string propertyName)
    {
        Candidate = candidate;
        PropertyName = propertyName;
    }

    public FieldCandidate Candidate { get; }
    public string PropertyName { get; }
}
