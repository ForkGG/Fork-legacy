# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Fork is a Windows desktop GUI application for managing Minecraft servers and proxy networks. Built with C# 12 / .NET 8.0-windows using WPF.

## Build & Run

```powershell
dotnet build Fork.sln            # Debug build
dotnet build Fork.sln -c Release # Release build
dotnet run --project Fork.csproj # Run the application
```

There are no automated tests in this project.

## Code Quality

ReSharper/JetBrains InspectCode runs in CI (`.github/workflows/reshaper-inspect.yml`) on push to master/dev/releases and on PRs. Fix any ReSharper warnings before submitting changes.

## Architecture

The project follows MVVM with a clear four-layer structure:

**View** (`View/Xaml2/`) — WPF/XAML UI. `View/Xaml/` is legacy and largely unused; new UI work belongs in `View/Xaml2/`.

**ViewModel** (`ViewModel/`) — Data binding layer. `EntityViewModel` is the base class for both `ServerViewModel` and `NetworkViewModel`. ViewModels use `INotifyPropertyChanged` (wired automatically via PropertyChanged.Fody).

**Business Logic** (`logic/`) — Core application logic organized into:
- `manager/` — Singletons: `ApplicationManager` (app lifecycle, Discord), `ServerManager` (entity collection), `VersionManager` (server JARs), `PluginManager`, `PlayerManager`, `ServerAutomationManager`
- `WebRequesters/` — One requester per server type (Paper, Spigot, Waterfall, Purpur, Fabric) plus `PluginWebRequester` and `WebSocketHandler` (Discord Rich Presence)
- `BackgroundWorker/` — Performance monitoring workers (CPU, memory, disk) per server
- `CustomConsole/` — Console I/O abstraction for server process stdin/stdout
- `persistence/` — JSON/YAML/Properties file serialization
- `Controller/` — Network and API controllers

**Data / Persistence** (`logic/model/`, `logic/persistence/`) — Domain entities (`Server`, `Network`, `ServerVersion`, `Player`, etc.) serialized to `entities.json`; individual server configs stored as `server.properties` (Java Properties format) and YAML files parsed with YamlDotNet.

## Key Design Patterns

- **Singleton managers**: `ApplicationManager.Instance`, `ServerManager.Instance`, `VersionManager.Instance` — lazy-initialized, thread-safe singletons that coordinate global state.
- **WebRequester per server type**: Each Minecraft server software (Paper, Spigot, etc.) has its own requester class in `logic/WebRequesters/` that fetches version metadata and download URLs from the respective external API.
- **EntityViewModel wraps entities**: The ViewModel layer adds UI state (console message collections, performance stats, running process handle) on top of the plain model entities.
- **Persistence via serializers**: `EntitySerializer` (entities.json), `AppSettingsSerializer` (app settings), `FileReader`/`FileWriter` (server.properties), `SettingsReader` (YAML) — each handles one file format/concern.

## Key Dependencies

| Package | Purpose |
|---|---|
| Entity Framework Core 8 + SQLite | Player/stats database |
| Newtonsoft.Json | JSON serialization |
| YamlDotNet | Parsing Minecraft YAML configs |
| AvalonEdit | Embedded code/config editor |
| SharpZipLib | ZIP handling for server JARs |
| Websocket.Client | Discord WebSocket connection |
| HtmlAgilityPack | Web scraping for version/plugin data |
| gong-wpf-dragdrop | Drag-and-drop UI support |
| PropertyChanged.Fody | AOP `INotifyPropertyChanged` wiring |
