# DH.SamplePlugin

This is a reference implementation of a DH plugin.

## Functionality

- Demonstrates how to implement the `IPlugin` interface.
- Shows how to register a `ViewContribution` (a simple Counter view).
- Manages a background task in `StartAsync` that updates a counter, showing lifecycle management.

## Key Files

- `SamplePlugin.cs`: The plugin entry point.
- `CounterView.axaml`: The UI view contributed to the workbench.
