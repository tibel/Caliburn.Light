# Caliburn.Light.Core

[![NuGet](https://img.shields.io/nuget/v/Caliburn.Light.Core.svg)](https://www.nuget.org/packages/Caliburn.Light.Core/)

The core package of Caliburn.Light - a magic-free, powerful MVVM framework for building modern .NET applications.

## Overview

Caliburn.Light.Core provides the platform-agnostic foundation for MVVM applications, including:

- **ViewModels**: Base classes and interfaces for building reactive view models
- **Commands**: Full `ICommand` support with `DelegateCommand` and `AsyncCommand`
- **Validation**: Comprehensive validation framework with `IValidator` and rule-based validation
- **Event Aggregation**: Loosely-coupled communication via `IEventAggregator`
- **Screen Management**: Lifecycle management with conductors and activation/deactivation
- **Parent-aware composition**: Parent association through `IParentAware` and `ParentAware`
- **Observable properties**: Source-generated properties backed by `BindableObject.SetProperty`
- **Weak Events**: Memory-efficient event handling

## Generated Properties

The Core package includes an incremental source generator. Mark a private field in a `partial`
class derived from `BindableObject` to generate a public property:

```csharp
using Caliburn.Light;

public partial class PersonViewModel : BindableObject
{
    [ObservableProperty]
    private string? _name;
}
```

Generated setters use `SetProperty`, preserving equality checks and change notifications. Add
`[NotifyPropertyChangedFor(nameof(FullName))]` to an annotated field to raise a dependent
property's `PropertyChanged` notification after a successful update. The generator is bundled
in this NuGet package; no additional package is needed.

## Documentation

For complete documentation, visit the [Caliburn.Light documentation](https://github.com/tibel/Caliburn.Light/tree/main/docs).

## License

Caliburn.Light is licensed under the [MIT license](https://github.com/tibel/Caliburn.Light/blob/main/LICENSE).
