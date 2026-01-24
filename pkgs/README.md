# Plugin packages

This folder contains packaged plugins (`*.zip`) generated from the built app output.

Generate packages:

- From repo root:
  - `dotnet run --project DH.AppHost.csproj` (or `dotnet build DH.sln`)
  - `./build/scripts/package-plugins.ps1 -Configuration Debug`

The script reads each plugin's `plugin.json` and outputs `<id>-<version>.zip`.
