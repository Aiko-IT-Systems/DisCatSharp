---
uid: modules_audio_voice_video
title: Experimental Video
author: DisCatSharp Team
---

# Experimental Video

`DisCatSharp.Voice` has an experimental camera-video path. It negotiates voice video streams, lets an application send pre-encoded H.264, H.265, VP8, VP9, or AV1 frames, and raises received encoded frames after RTP reassembly and transport/DAVE decryption.

This is a low-level media API. It does not capture a camera, encode pixels, or decode frames for display. Supply Annex B H.264/H.265 access units, raw VP8/VP9 frames, or a low-overhead AV1 temporal unit from an encoder, then decode frames received from `VideoFrameReceived` yourself.

## Offer camera streams

Configure one or more simulcast layers before connecting. Discord assigns the RTP and RTX SSRCs in READY.

```csharp
using DisCatSharp.Voice;
using DisCatSharp.Voice.Entities;

client.UseVoice(new VoiceConfiguration
{
    EnableIncoming = true,
    EnableVideo = true,
    VideoStreams =
    [
        new VoiceVideoStreamConfiguration(
            rid: "100",
            quality: 100,
            maxFramerate: 30,
            maxResolution: new VoiceVideoResolution(1280, 720),
            maxBitrate: 2_500_000)
    ]
});
```

`VideoStreams` controls what the connection offers. `EnableVideo` enables reception and causes the default Media Sink Wants policy to request incoming media; `EnableIncoming` separately controls local audio decoding and dispatch.

When Discord assigns a fresh voice session after a server reallocation, the connection carries forward the desired active layers and sends their OP12 state again after the new transport is ready. A paused owner stream remains inactive until resumed.

## Send encoded H.264

Activate the negotiated layer, then send each complete Annex B access unit from your encoder:

```csharp
await connection.SetVideoStreamActiveAsync("100", active: true);

// Call once for each encoder output frame. Supply Annex B start codes.
await connection.SendVideoFrameAsync("100", encodedAnnexBFrame, cancellationToken);
```

The implementation packetizes H.264 NAL units using single-NAL and FU-A RTP packets, adds video header extensions, applies DAVE to each complete access unit when DAVE is active, and applies Discord's negotiated UDP transport encryption to each RTP packet. Frame timestamps use the configured maximum frame rate (30 fps when omitted). Keep calls serialized for each RID; the connection serializes sends internally.

VP8, VP9, H.265, and AV1 can also be selected in `VideoCodecs`. `SendVideoFrameAsync` accepts raw VP8/VP9 frames, Annex B H.265 access units, or an AV1 temporal unit made up of low-overhead OBUs. It adds each codec's RTP payload framing, fragments frames or OBUs, and sets the marker on the final packet. With DAVE active, the native libdave encryptor must support the selected codec. H.264 remains the default offer; opt into another codec explicitly so its encoder and decoder support are not assumed.

This method does not pace to a capture clock, tune encoder bitrate from Media Sink Wants, generate keyframes on request, or implement congestion control. The encoder should honor the selected simulcast layer's configured resolution, frame rate, and bitrate.

## Go Live stream RTC

Go Live does not reuse the parent voice transport. `CreateStreamAsync` sends Gateway CREATE_STREAM and connects the separately allocated RTC session. `WatchStreamAsync` does the same for a stream key. Keep the parent voice connection alive for as long as the stream connection is active.

```csharp
var voice = client.UseVoice(configuration);
var parent = await voice.ConnectAsync(voiceChannel);

// Create a stream to the channel. Its VoiceConnection has independent UDP,
// encryption, SSRC and DAVE state. The owner can send frames through it.
var stream = await voice.CreateStreamAsync(parent, cancellationToken: cancellationToken);
await stream.SetVideoStreamActiveAsync("100", active: true);
await stream.SendVideoFrameAsync("100", encodedAnnexBFrame, cancellationToken);
stream.Disconnect();
```

To watch a different user's stream, use the same parent connection and a stream key received from Discord. The returned connection raises `VideoFrameReceived`:

```csharp
var viewer = await voice.WatchStreamAsync(parent, streamKey, cancellationToken);
viewer.VideoFrameReceived += (_, frame) =>
{
    Console.WriteLine($"Received {frame.EncodedData.Length} H.264 bytes from {frame.UserId}");
    return Task.CompletedTask;
};
viewer.Disconnect();
```

The stream owner can request pause or resume through the parent `VoiceExtension`. The method updates the stream RTC's OP12 layer state and sends the Gateway pause request. `IsStreamPaused` changes when Discord reports the new state; `StreamPaused` fires only when that reported state changes:

```cs
stream.StreamPaused += (_, args) =>
    Console.WriteLine(args.IsPaused ? "Stream paused" : "Stream resumed");
await voice.SetStreamPausedAsync(stream, paused: true);
```

The request returning only means the local voice state and Gateway sends completed. Discord's later stream event is authoritative, and the exact event following OP22 is inconsistent in the current docs, so this behavior remains experimental. The active layers from before pause are restored on resume; send a keyframe promptly so receivers can decode again.

Disconnect the returned stream `VoiceConnection` when finished; this sends the Gateway stream delete/disconnect opcode while leaving the parent voice connection up. Stream connections use their own RTC IDs and derive the DAVE group ID from the stream RTC server ID as described by Discord's current voice documentation. This path has build coverage only and has not been verified against live Go Live RTP.

## Receive encoded frames

```csharp
connection.VideoFrameReceived += (_, frame) =>
{
    Console.WriteLine($"Video from {frame.UserId}: {frame.EncodedData.Length} bytes, RTP timestamp {frame.Timestamp}");
    // Queue the Annex B access unit for your decoder/rendering pipeline.
    return Task.CompletedTask;
};
```

The event contains encoded data, not pixels. `Codec` identifies the negotiated format: H.264 and H.265 data are returned as Annex B, VP8 and VP9 as raw encoded frames, and AV1 as low-overhead OBU bytes. The receive path uses OP 12 SSRC mappings, buffers authenticated RTP packets in sequence order, and sends Generic NACK feedback for gaps under RTP-size AEAD transport. It can undo RTX encapsulation when a matching RTX stream and payload type were negotiated. Codec depacketization happens before DAVE decryption.

## Persistent DAVE keys (opt-in)

Persistent signing identity is separate from per-frame DAVE media encryption. It is disabled by default. To opt in:

```csharp
client.UseVoice(new VoiceConfiguration
{
    EnablePersistentDaveKeys = true
});
```

This reads `static_client_session_id` from voice READY, obtains the matching persisted key and Discord self-signature from libdave, registers the public key with Discord, and initializes the DAVE MLS session with that stable ID. This local experiment includes a Windows x64 native asset built from the matching libdave source with `PERSISTENT_KEYS=ON` and the `daveGetPersistedPublicKey` C API. Other native assets still require the same source/build change; the connection fails clearly when the loaded native library lacks the export. Enabling this setting persists cryptographic signing identity on the host; treat it as an explicit privacy and storage choice.

After disconnecting, call `VoiceConnection.RemovePersistentDaveKey()` to delete that connection's local key. It returns `true` when a stored key was removed. This only clears the local key store; it does not unregister the public key from Discord. The operation requires a matching native build that also exports `daveDeletePersistedKeyPair`.

## Current limits

- H.264, H.265, VP8, VP9, and AV1 packetization and reassembly are implemented for the supported encoded-frame forms. H.265 PACI packets and VP9/AV1 scalable-layer selection are not implemented. AV1 N-bit sequence-start detection is based on the presence of a sequence-header OBU, not a full AV1 frame parser.
- Authenticated RTP-size AEAD RTCP Receiver Reports and Generic NACK packets are parsed; the sender emits audio/video Sender Reports, sends Generic NACK for detected gaps, and retransmits retained video packets through RTX. Receive reordering is bounded to 64 packets per stream. A small unrepaired gap can hold later packets until RTX arrives or the window fills, and NACK feedback is sent once per missing sequence. Legacy XSalsa20 RTCP protection, compound RTCP parsing, transport-wide congestion feedback, bitrate adaptation, and keyframe requests are not implemented.
- Go Live uses a second independent RTC connection with its own Gateway stream allocation, UDP keys, SSRCs, and DAVE group. Initial create/watch, disconnect, server endpoint reallocation, and owner pause requests are implemented; live interoperability has not been validated.
- Persistent DAVE signing-key registration is opt-in. Only the local Windows x64 libdave asset in this experiment has the required custom build; other operating systems and architectures still lack it.
- The user supplied captures show signaling and mode changes, not RTP frame contents. They confirm the session shape and negotiated RTP-size AEAD mode, but do not verify interoperability of the media packet path with Discord.

Treat this feature as an experiment. Discord's video negotiation and media behavior may change, and successful builds do not establish live interoperability.
