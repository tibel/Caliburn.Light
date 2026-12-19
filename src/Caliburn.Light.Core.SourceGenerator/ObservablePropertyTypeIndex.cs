using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Caliburn.Light.SourceGeneration;

internal sealed class ObservablePropertyTypeIndex
{
    private ObservablePropertyTypeIndex(
        INamedTypeSymbol? bindableObjectType,
        ImmutableDictionary<string, ImmutableHashSet<string>> propertyNamesByType,
        ImmutableDictionary<string, ImmutableArray<ObservablePropertyTypeInfo>> derivedTypesByBase)
    {
        BindableObjectType = bindableObjectType;
        PropertyNamesByType = propertyNamesByType;
        DerivedTypesByBase = derivedTypesByBase;
    }

    public INamedTypeSymbol? BindableObjectType { get; }
    public ImmutableDictionary<string, ImmutableHashSet<string>> PropertyNamesByType { get; }
    public ImmutableDictionary<string, ImmutableArray<ObservablePropertyTypeInfo>> DerivedTypesByBase { get; }

    public ImmutableHashSet<string> GetPropertyNames(INamedTypeSymbol type)
    {
        return PropertyNamesByType.TryGetValue(GetTypeKey(type), out var propertyNames)
            ? propertyNames
            : ImmutableHashSet<string>.Empty;
    }

    public ImmutableArray<ObservablePropertyTypeInfo> GetDerivedTypes(INamedTypeSymbol type)
    {
        return DerivedTypesByBase.TryGetValue(GetTypeKey(type), out var derivedTypes)
            ? derivedTypes
            : ImmutableArray<ObservablePropertyTypeInfo>.Empty;
    }

    public static ObservablePropertyTypeIndex Create(
        ImmutableArray<ObservablePropertyTypeInfo> types,
        INamedTypeSymbol? bindableObjectType)
    {
        var propertyNamesByType = ImmutableDictionary.CreateBuilder<string, ImmutableHashSet<string>>(
            StringComparer.Ordinal);
        var derivedTypesByBase = new Dictionary<string, List<ObservablePropertyTypeInfo>>(StringComparer.Ordinal);
        foreach (var typeInfo in types.GroupBy(type => type.TypeKey, StringComparer.Ordinal).Select(group => group.First()))
        {
            propertyNamesByType[typeInfo.TypeKey] = typeInfo.PropertyNames;
            foreach (var baseTypeKey in typeInfo.BaseTypeKeys)
            {
                if (!derivedTypesByBase.TryGetValue(baseTypeKey, out var derivedTypes))
                {
                    derivedTypes = new List<ObservablePropertyTypeInfo>();
                    derivedTypesByBase.Add(baseTypeKey, derivedTypes);
                }

                derivedTypes.Add(typeInfo);
            }
        }

        var immutableDerivedTypesByBase = derivedTypesByBase.ToImmutableDictionary(
            pair => pair.Key,
            pair => pair.Value
                .OrderBy(typeInfo => typeInfo.TypeKey, StringComparer.Ordinal)
                .ToImmutableArray(),
            StringComparer.Ordinal);
        return new ObservablePropertyTypeIndex(
            bindableObjectType,
            propertyNamesByType.ToImmutable(),
            immutableDerivedTypesByBase);
    }

    public static string GetTypeKey(INamedTypeSymbol type)
    {
        return type.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }
}

internal sealed class ObservablePropertyTypeInfo
{
    public ObservablePropertyTypeInfo(
        string typeKey,
        ImmutableHashSet<string> propertyNames,
        ImmutableArray<string> baseTypeKeys)
    {
        TypeKey = typeKey;
        PropertyNames = propertyNames;
        BaseTypeKeys = baseTypeKeys;
    }

    public string TypeKey { get; }
    public ImmutableHashSet<string> PropertyNames { get; }
    public ImmutableArray<string> BaseTypeKeys { get; }
}

internal sealed class ObservablePropertyTypeInfoComparer : IEqualityComparer<ObservablePropertyTypeInfo>
{
    public static readonly ObservablePropertyTypeInfoComparer Instance = new();

    public bool Equals(ObservablePropertyTypeInfo? x, ObservablePropertyTypeInfo? y)
    {
        return ReferenceEquals(x, y) ||
               (x is not null &&
                y is not null &&
                x.TypeKey == y.TypeKey &&
                x.PropertyNames.SetEquals(y.PropertyNames) &&
                x.BaseTypeKeys.SequenceEqual(y.BaseTypeKeys, StringComparer.Ordinal));
    }

    public int GetHashCode(ObservablePropertyTypeInfo obj)
    {
        unchecked
        {
            var hashCode = StringComparer.Ordinal.GetHashCode(obj.TypeKey);
            foreach (var propertyName in obj.PropertyNames.OrderBy(name => name, StringComparer.Ordinal))
                hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(propertyName);
            foreach (var baseTypeKey in obj.BaseTypeKeys)
                hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(baseTypeKey);
            return hashCode;
        }
    }
}

internal sealed class ObservablePropertyTypeIndexComparer : IEqualityComparer<ObservablePropertyTypeIndex>
{
    public static readonly ObservablePropertyTypeIndexComparer Instance = new();

    public bool Equals(ObservablePropertyTypeIndex? x, ObservablePropertyTypeIndex? y)
    {
        if (ReferenceEquals(x, y))
            return true;

        if (x is null ||
            y is null ||
            !SymbolEqualityComparer.Default.Equals(x.BindableObjectType, y.BindableObjectType) ||
            x.PropertyNamesByType.Count != y.PropertyNamesByType.Count ||
            x.DerivedTypesByBase.Count != y.DerivedTypesByBase.Count)
        {
            return false;
        }

        foreach (var pair in x.PropertyNamesByType)
        {
            if (!y.PropertyNamesByType.TryGetValue(pair.Key, out var otherPropertyNames) ||
                !pair.Value.SetEquals(otherPropertyNames))
            {
                return false;
            }
        }

        foreach (var pair in x.DerivedTypesByBase)
        {
            if (!y.DerivedTypesByBase.TryGetValue(pair.Key, out var otherTypes) ||
                pair.Value.Length != otherTypes.Length)
            {
                return false;
            }

            for (var i = 0; i < pair.Value.Length; i++)
            {
                if (pair.Value[i].TypeKey != otherTypes[i].TypeKey ||
                    !pair.Value[i].PropertyNames.SetEquals(otherTypes[i].PropertyNames))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public int GetHashCode(ObservablePropertyTypeIndex obj)
    {
        unchecked
        {
            var hashCode = obj.BindableObjectType is null
                ? 17
                : SymbolEqualityComparer.Default.GetHashCode(obj.BindableObjectType);
            foreach (var pair in obj.PropertyNamesByType.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(pair.Key);
                foreach (var propertyName in pair.Value.OrderBy(name => name, StringComparer.Ordinal))
                    hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(propertyName);
            }

            foreach (var pair in obj.DerivedTypesByBase.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(pair.Key);
                foreach (var derivedType in pair.Value)
                {
                    hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(derivedType.TypeKey);
                    foreach (var propertyName in derivedType.PropertyNames.OrderBy(
                                 name => name,
                                 StringComparer.Ordinal))
                    {
                        hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(propertyName);
                    }
                }
            }

            return hashCode;
        }
    }
}
