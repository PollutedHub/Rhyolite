<div align="center">

# MCR Client — MineCraft Reborn

</div>

**MCR Client** is a personal terminal client for **Minecraft Java Edition**, built on
[Minecraft Console Client (MCC) 2.0](https://github.com/MCCTeam/Minecraft-Console-Client) by MCC Team
(MIT license, see [LICENSE.md](LICENSE.md)). It keeps MCC's features: chat, commands, the classic console and the TUI, Beacon scripts and plugins.

> [!NOTE]
> Based on MCC 2.0 early-access.13. Internal code keeps the `Mcc.*` names so MCC updates can still be merged in.

## Run it (Windows)

Ready-made build: unzip `MCR-Client-win-x64.zip` and run `McrClient.exe`.
No .NET install is needed.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) (10.0.401 or newer), then from this folder:

```powershell
dotnet build src/Mcc.Cli/Mcc.Cli.csproj -c Release
dotnet src/Mcc.Cli/bin/Release/net10.0/McrClient.dll
```

To make a stand-alone Windows .exe:

```powershell
dotnet publish src/Mcc.Cli/Mcc.Cli.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/win-x64
```

Run the tests with `dotnet test src/Mcc.Cli.Tests/Mcc.Cli.Tests.csproj -c Release`.

## MCC documentation

MCR Client works like MCC, so MCC's documentation applies: [docs](docs/index.md),
[first session](docs/getting-started/first-session.md), [configuration](docs/client/configuration.md),
[commands](docs/commands/index.md), [Beacon scripts](docs/beacon/index.md), [plugins](docs/plugins/index.md).

## Credits

MCR Client is a fork of Minecraft Console Client by MCC Team and contributors, used under the MIT license.
ConsoleInteractive is by breadbyte, also MIT. Please report MCR bugs to the MCR owner, not to the MCC team.

## License

MCC 2.0 uses the [MIT license](LICENSE.md). External dependencies retain their own licenses.
