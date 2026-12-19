# Release Tracking

## Unshipped

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
CLG001 | SourceGeneration | Error | Observable fields require non-file-local partial BindableObject classes
CLG002 | SourceGeneration | Error | Observable backing fields must be private, mutable, non-volatile instance fields
CLG003 | SourceGeneration | Error | Observable backing fields must produce valid property names
CLG004 | SourceGeneration | Error | Generated property names must be unique
CLG005 | SourceGeneration | Error | Dependent property names must not be empty
CLG006 | SourceGeneration | Warning | Dependent property names should match properties on the type, its base types, or its interfaces
CLG007 | SourceGeneration | Warning | NotifyPropertyChangedFor requires ObservableProperty
CLG008 | SourceGeneration | Warning | Generated properties should not hide inherited members
CLG009 | SourceGeneration | Error | Generated properties cannot expose field types less accessible than the property
