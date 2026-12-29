using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

using Concentus;
using Concentus.Oggfile;

namespace DisCatSharp.Experimental;

/// <summary>
///     Represents various <see cref="AudioHelper" />s.
/// </summary>
public static class AudioHelper
{
	/// <summary>
	///     Gets the audio duration in seconds.
	/// </summary>
	/// <param name="opusStream">The audio stream.</param>
	/// <returns>The duration in seconds.</returns>
	public static (Stream Stream, float DurationSeconds) GetOpusAudioDurationInSeconds(this Stream opusStream)
	{
		var (_, duration) = GetOpusAudioMetrics(opusStream);
		ValidateVoiceMessageDuration(duration);
		return (opusStream, duration);
	}

	/// <summary>
	///     Generates normalized, time-ordered waveform amplitudes.
	/// </summary>
	/// <param name="opusStream">The audio stream.</param>
	/// <param name="maxWaveformSize">The positive number of amplitude bytes to generate.</param>
	/// <returns>The waveform as a byte array.</returns>
	public static (Stream Stream, byte[] Waveform) GenerateWaveformBytes(this Stream opusStream, int maxWaveformSize = 200)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWaveformSize);
		var (sampleCount, _) = GetOpusAudioMetrics(opusStream);
		return (opusStream, GenerateWaveformBytes(opusStream, sampleCount, maxWaveformSize));
	}

	/// <summary>
	///     Generates the waveform bytes and calculates the duration in seconds.
	/// </summary>
	/// <param name="opusStream">The audio stream.</param>
	/// <returns>The generated data.</returns>
	public static (float DurationSeconds, byte[] Waveform) GetDurationAndWaveformBytes(this Stream opusStream)
	{
		var (sampleCount, duration) = GetOpusAudioMetrics(opusStream);
		ValidateVoiceMessageDuration(duration);
		return (duration, GenerateWaveformBytes(opusStream, sampleCount, 200));
	}

	/// <summary>
	///     Counts decoded mono PCM samples and accumulates the duration in seconds.
	/// </summary>
	/// <param name="opusStream">The seekable Ogg/Opus stream to decode and rewind.</param>
	/// <returns>The decoded sample count and duration.</returns>
	private static (long SampleCount, float DurationSeconds) GetOpusAudioMetrics(Stream opusStream)
	{
		opusStream.Seek(0, SeekOrigin.Begin);
		long sampleCount = 0;
		float totalSeconds = 0;
		using var decoder = OpusCodecFactory.CreateDecoder(48000, 1);
		var oggIn = new OpusOggReadStream(decoder, opusStream);

		while (oggIn.HasNextPacket)
		{
			var packet = oggIn.DecodeNextPacket();
			if (packet is null)
				continue;

			sampleCount += packet.Length;
			totalSeconds += packet.Length / 48000f;
		}

		opusStream.Seek(0, SeekOrigin.Begin);
		return (sampleCount, totalSeconds);
	}

	/// <summary>
	///     Checks the decoded duration against the voice message ceiling.
	/// </summary>
	/// <param name="duration">The decoded duration in seconds.</param>
	private static void ValidateVoiceMessageDuration(float duration)
	{
		if (duration > 1200)
			throw new InvalidOperationException("Voice message duration exceeds the maximum allowed length of 20 minutes.");
	}

	/// <summary>
	///     Measures RMS amplitude in adjacent time windows and scales it relative to the loudest window.
	/// </summary>
	/// <param name="opusStream">The seekable Ogg/Opus stream to decode and rewind.</param>
	/// <param name="sampleCount">The decoded mono sample count from the first pass.</param>
	/// <param name="waveformSize">The number of time windows to encode.</param>
	/// <returns>One unsigned amplitude byte per window, in playback order.</returns>
	private static byte[] GenerateWaveformBytes(Stream opusStream, long sampleCount, int waveformSize)
	{
		var waveform = new byte[waveformSize];
		if (sampleCount is 0)
			return waveform;

		opusStream.Seek(0, SeekOrigin.Begin);
		using var decoder = OpusCodecFactory.CreateDecoder(48000, 1);
		var oggIn = new OpusOggReadStream(decoder, opusStream);
		var energy = new double[waveformSize];
		var counts = new long[waveformSize];
		long position = 0;

		while (oggIn.HasNextPacket)
		{
			var packet = oggIn.DecodeNextPacket();
			if (packet is null)
				continue;

			foreach (var sample in packet)
			{
				var bucket = (int)(position * waveformSize / sampleCount);
				energy[bucket] += (double)sample * sample;
				counts[bucket]++;
				position++;
			}
		}

		var peak = 0d;
		for (var i = 0; i < waveformSize; i++)
		{
			if (counts[i] is 0)
				continue;

			energy[i] = Math.Sqrt(energy[i] / counts[i]);
			peak = Math.Max(peak, energy[i]);
		}

		if (peak > 0)
			for (var i = 0; i < waveformSize; i++)
				waveform[i] = (byte)Math.Round(energy[i] / peak * byte.MaxValue);

		opusStream.Seek(0, SeekOrigin.Begin);
		return waveform;
	}

	/// <summary>
	///     Converts an input stream to Discord's expected voice message format.
	/// </summary>
	/// <param name="inputStream">The audio source stream.</param>
	/// <returns>The audio result stream.</returns>
	public static async Task<Stream> ConvertToOggOpusAsync(this Stream inputStream)
	{
		inputStream.Seek(0, SeekOrigin.Begin);
		var outputStream = new MemoryStream();
		var tempFileName = Path.GetTempFileName();
		await using (var fileStream = new FileStream(tempFileName, FileMode.Create, FileAccess.Write))
		{
			await inputStream.CopyToAsync(fileStream);
		}

		var ffmpeg = new ProcessStartInfo
		{
			FileName = "ffmpeg",
			Arguments = $"-i {tempFileName} -ar 48000 -c:a libopus -b:a 28k -ac 1 -compression_level 10 -buffer_size 2048000 -f ogg -threads 8 -err_detect ignore_err pipe:1",
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};

		Console.WriteLine("Starting FFmpeg process...");
		var process = Process.Start(ffmpeg) ?? throw new InvalidOperationException("Failed to start FFmpeg process");

		try
		{
			process.ErrorDataReceived += (s, e) =>
			{
				if (!string.IsNullOrWhiteSpace(e.Data))
					Console.WriteLine($"FFmpeg error: {e.Data}");
			};

			Console.WriteLine("Copying input stream to FFmpeg...");
			await inputStream.CopyToAsync(process.StandardInput.BaseStream);
			process.StandardInput.Close();

			Console.WriteLine("Reading output stream from FFmpeg...");
			await process.StandardOutput.BaseStream.CopyToAsync(outputStream);
			process.StandardOutput.Close();

			Console.WriteLine("Waiting for FFmpeg process to exit...");
			var processTask = process.WaitForExitAsync();
			if (await Task.WhenAny(processTask, Task.Delay(TimeSpan.FromMinutes(5))) == processTask)
				Console.WriteLine("FFmpeg process completed successfully.");
			else
			{
				process.Kill();
				throw new TimeoutException("FFmpeg process timed out.");
			}

			if (process.ExitCode != 0)
				throw new InvalidOperationException($"FFmpeg process failed with exit code {process.ExitCode}.");
		}
		catch (Exception ex)
		{
			Console.WriteLine($"An error occurred during the FFmpeg process: {ex.Message}");
			throw;
		}
		finally
		{
			outputStream.Seek(0, SeekOrigin.Begin);
			process.Dispose();
			await inputStream.DisposeAsync();
			File.Delete(tempFileName);
		}

		return outputStream;
	}
}
