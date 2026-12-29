using System;
using System.IO;
using System.Linq;

using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;

using DisCatSharp.Experimental;

using Xunit;

namespace DisCatSharp.Copilot.Tests;

/// <summary>
///     Regressions for the voice-message timeline encoded in the waveform bytes.
/// </summary>
public sealed class VoiceWaveformRegressionTests
{
	/// <summary>
	///     Asserts silence, a loud section, and a quieter section remain in playback order.
	/// </summary>
	[Fact]
	public void GenerateWaveformBytes_PreservesTheAmplitudeTimeline()
	{
		using var stream = EncodeSections(0, 12000, 2400);
		var (returned, waveform) = stream.GenerateWaveformBytes(30);

		Assert.Same(stream, returned);
		Assert.Equal(0L, stream.Position);
		Assert.Equal(30, waveform.Length);
		Assert.All(waveform[1..8], static bar => Assert.InRange(bar, (byte)0, (byte)4));
		Assert.All(waveform[12..18], static bar => Assert.InRange(bar, (byte)180, byte.MaxValue));
		Assert.All(waveform[22..28], static bar => Assert.InRange(bar, (byte)20, (byte)100));

		var (duration, combined) = stream.GetDurationAndWaveformBytes();
		Assert.InRange(duration, 2.95f, 3.05f);
		Assert.Equal(200, combined.Length);
		Assert.Equal(byte.MaxValue, combined.Max());
		Assert.Equal(0L, stream.Position);
	}

	/// <summary>
	///     Asserts normalizing a completely silent clip leaves every bar at zero.
	/// </summary>
	[Fact]
	public void GetDurationAndWaveformBytes_DoesNotAmplifySilence()
	{
		using var stream = EncodeSections(0);
		var (duration, waveform) = stream.GetDurationAndWaveformBytes();

		Assert.InRange(duration, 0.95f, 1.05f);
		Assert.All(waveform, static bar => Assert.Equal((byte)0, bar));
		Assert.Equal(0L, stream.Position);
	}

	/// <summary>
	///     Encodes one second of a constant-amplitude test signal per input value.
	/// </summary>
	/// <param name="amplitudes">The consecutive section amplitudes, where zero is silence.</param>
	/// <returns>The seekable synthetic mono Ogg/Opus stream.</returns>
	private static MemoryStream EncodeSections(params int[] amplitudes)
	{
		const int sampleRate = 48000;
		var stream = new MemoryStream();
		using var encoder = OpusCodecFactory.CreateEncoder(sampleRate, 1, OpusApplication.OPUS_APPLICATION_AUDIO);
		var output = new OpusOggWriteStream(encoder, stream, inputSampleRate: sampleRate, leaveOpen: true);
		var buffer = new short[sampleRate];

		foreach (var amplitude in amplitudes)
		{
			for (var i = 0; i < buffer.Length; i++)
				buffer[i] = (short)(amplitude * Math.Sin(2 * Math.PI * 440 * i / sampleRate));

			output.WriteSamples(buffer, 0, buffer.Length);
		}

		output.Finish();
		stream.Position = 0;
		return stream;
	}
}
