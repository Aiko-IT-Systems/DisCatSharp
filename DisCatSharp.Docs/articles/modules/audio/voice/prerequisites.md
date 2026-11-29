---
uid: modules_audio_voice_prerequisites
title: Voice Prerequisites
author: DisCatSharp Team
---

# Voice Prerequisites

This page covers what you need before using `DisCatSharp.Voice`.

## 1. Install the Voice Packages

Reference both packages at the same version, including the same nightly suffix when using a nightly.

```xml
<PackageReference Include="DisCatSharp.Voice" Version="10.7.1" />
<PackageReference Include="DisCatSharp.Voice.Natives" Version="10.7.1" />
```

## 2. Enable Required Gateway Intent

Voice connect and movement events require `GuildVoiceStates`.

```csharp
var client = new DiscordClient(new DiscordConfiguration
{
    Token = "...",
    TokenType = TokenType.Bot,
    Intents = DiscordIntents.AllUnprivileged | DiscordIntents.GuildVoiceStates
});
```

## 3. Native Dependencies by Platform

`DisCatSharp.Voice` relies on native libraries (`libopus`, `libsodium`, and for DAVE, `libdave`).

### Windows

The Windows x64 package includes Release native binaries. Install the [Microsoft Visual C++ x64 Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist) if the system is missing the release C++ runtime.

### macOS

The bundled libdave targets macOS 15 or later on Intel and macOS 26 or later on Apple Silicon.

If you run outside packaged natives, install dependencies with Homebrew:

```bash
brew install opus libsodium
```

### Linux (Debian/Ubuntu)

The Linux x64 and ARM64 jobs build and test on Ubuntu 24.04 with glibc 2.39. The bundled libdave requires at least glibc 2.38.

If you run outside packaged natives:

```bash
sudo apt-get install libopus0 libopus-dev
sudo apt-get install libsodium23 libsodium-dev
```

For older distros, `libsodium` package names can differ (`libsodium18`, `libsodium13`, etc.).

## 4. DAVE Support

DAVE is Discord's end-to-end voice encryption protocol. DisCatSharp negotiates and uses it automatically when the channel requires it.

Prebuilt `libdave` binaries in `DisCatSharp.Voice.Natives` are available for:

| Platform | Architectures |
| --- | --- |
| Windows | x64 |
| Linux | x64, arm64 |
| macOS | x64, arm64 |

The managed bindings for libdave 1.3.0 require a matching native library. Update the managed and native packages together. When Discord negotiates DAVE, a missing or incompatible libdave fails the voice handshake with a dependency error.

## 5. Voice Configuration Defaults

```csharp
using DisCatSharp.Voice;
using DisCatSharp.Voice.Enums;

client.UseVoice(new VoiceConfiguration
{
    EnableIncoming = false,
    EnableExternalOpus = false,
    EnableDebugLogging = false,
    MaxDaveProtocolVersion = 1,
    DavePendingAudioBehavior = DavePendingAudioBehavior.PassThrough
});
```

Relevant behavior:

- `MaxDaveProtocolVersion = 1` advertises DAVE support. Version negotiation and later transitions are handled automatically.
- `MaxDaveProtocolVersion = 0` advertises protocol-0-only operation.
- `DavePendingAudioBehavior` is consulted only when no current sender mode is usable. It does not interrupt an established old epoch while the next transition is being prepared, and it does not block protocol-0 passthrough.
- `EnableExternalOpus` must be `true` before using `BindExternalOpusSourceAsync` or `VoiceOutputController`.
- `EnableIncoming` must be `true` before subscribing for decoded incoming media.

## See Also

- [Voice Overview](xref:modules_audio_voice)
- [Transmitting Audio](xref:modules_audio_voice_transmit)
- [Receiving Audio](xref:modules_audio_voice_receive)
- [Voice Events](xref:modules_audio_voice_events)
- [Voice Architecture](xref:modules_audio_voice_architecture)
