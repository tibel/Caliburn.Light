using System;

namespace Caliburn.Light;

/// <summary>
/// Marks a backing field for observable property generation.
/// </summary>
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public sealed class ObservablePropertyAttribute : Attribute
{
}

/// <summary>
/// Notifies a dependent property when an observable backing field changes.
/// </summary>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = true, Inherited = false)]
public sealed class NotifyPropertyChangedForAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NotifyPropertyChangedForAttribute"/> class.
    /// </summary>
    /// <param name="propertyName">The name of the dependent property.</param>
    public NotifyPropertyChangedForAttribute(string propertyName)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        PropertyName = propertyName;
    }

    /// <summary>
    /// Gets the name of the dependent property.
    /// </summary>
    public string PropertyName { get; }
}
