using Microsoft.CodeAnalysis;

namespace Caliburn.Light.SourceGeneration;

internal static class ObservablePropertyDiagnostics
{
    internal static readonly DiagnosticDescriptor UnsupportedContainingType = new(
        "CLG001",
        "Observable property requires a partial BindableObject type",
        "Field '{0}' must be declared in a non-file-local partial class derived from Caliburn.Light.BindableObject",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor InvalidBackingField = new(
        "CLG002",
        "Invalid observable backing field",
        "Field '{0}' must be a private, mutable, non-volatile instance field",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor InvalidPropertyName = new(
        "CLG003",
        "Invalid generated property name",
        "Field '{0}' does not produce a valid property name",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor DuplicatePropertyName = new(
        "CLG004",
        "Duplicate generated property",
        "Property '{0}' is already declared or generated in this type",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor InvalidDependentPropertyName = new(
        "CLG005",
        "Invalid dependent property name",
        "Field '{0}' has an empty dependent property name",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor UnknownDependentProperty = new(
        "CLG006",
        "Unknown dependent property",
        "Dependent property '{0}' on field '{1}' is not declared in this type, its base types, or its interfaces",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor DependentPropertyRequiresObservableProperty = new(
        "CLG007",
        "Dependent notification requires an observable property",
        "Field '{0}' uses NotifyPropertyChangedFor but is not marked with ObservableProperty",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor InheritedMemberCollision = new(
        "CLG008",
        "Generated property hides inherited member",
        "Generated property '{0}' hides inherited member '{1}'",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor InaccessiblePropertyType = new(
        "CLG009",
        "Backing field type is less accessible than generated property",
        "Field '{0}' has type '{1}', which is less accessible than generated property '{2}'",
        "Caliburn.Light.SourceGeneration",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);
}
