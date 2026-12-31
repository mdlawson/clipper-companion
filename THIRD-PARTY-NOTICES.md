# Third-party software

Nothing here is copied into this repository. NuGet downloads the packages when you build.

## Part of the built app

| Package | Copyright | Licence |
|---|---|---|
| [HidSharp](https://software.seekye.com/hidsharp) 2.6.4 | James F. Bellinger | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) |
| [H.NotifyIcon.WinUI](https://github.com/HavenDV/H.NotifyIcon) 2.4.1, with H.NotifyIcon and H.GeneratedIcons.System.Drawing | HavenDV and contributors | [MIT](https://licenses.nuget.org/MIT) |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) 8.4.2 | .NET Foundation and contributors | [MIT](https://licenses.nuget.org/MIT) |
| [System.Drawing.Common, System.Numerics.Tensors](https://github.com/dotnet/dotnet) | Microsoft | [MIT](https://licenses.nuget.org/MIT) |
| [Microsoft.WindowsAppSDK](https://github.com/microsoft/windowsappsdk) 2.7.2 | Microsoft | Microsoft's licence, in the package as `license.txt` |

## Only for building

Microsoft.Windows.SDK.BuildTools and its parts, under Microsoft's licences, which are in the packages.

## Only for tests

| Package | Licence |
|---|---|
| [xunit](https://github.com/xunit/xunit) and its runner | [Apache 2.0](https://licenses.nuget.org/Apache-2.0) |
| [Microsoft.NET.Test.Sdk](https://github.com/microsoft/vstest) | [MIT](https://licenses.nuget.org/MIT) |
| [Unicorn](https://github.com/unicorn-engine/unicorn) 2.1.0 | GPL 2. Only `tests/Clipper.Firmware.Tests` uses it, and the app never does. Don't hand out compiled copies of those tests |
