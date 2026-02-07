# DH.GuiDesignerPlugin

This plugin integrates the `NewAvalonia` GUI Designer into the DH Workbench.

## Functionality

- Provides a drag-and-drop interface for designing UI layouts.
- Supports property editing and component configuration.
- Integrates with the main application's theme and layout system.

## Dependencies

- `NewAvalonia.dll` (Provided by Host)
- `AlgorithmModule.dll` (Provided by Host)

## Note on Packaging

When packaging this plugin, exclude the host-provided DLLs to avoid type conflicts. The `package-plugins.ps1` script handles this automatically.
