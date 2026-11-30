using System;

namespace DisCatSharp.Voice.Entities;

/// <summary>
///     Describes one outbound video layer to offer when establishing a voice connection.
/// </summary>
public sealed record VoiceVideoStreamConfiguration
{
	/// <summary>
	///     Initializes a video simulcast layer.
	/// </summary>
	/// <param name="rid">Printable ASCII RTP stream ID of at most 16 characters, commonly the target quality such as <c>100</c> or <c>50</c>.</param>
	/// <param name="quality">Layer quality from 0 through 100.</param>
	/// <param name="maxFramerate">Maximum frame rate in frames per second.</param>
	/// <param name="maxResolution">Maximum frame dimensions.</param>
	/// <param name="maxBitrate">Maximum bitrate in bits per second.</param>
	public VoiceVideoStreamConfiguration(string rid, int quality = 100, int? maxFramerate = null, VoiceVideoResolution? maxResolution = null, int? maxBitrate = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(rid);
		if (rid.Length > 16)
			throw new ArgumentOutOfRangeException(nameof(rid), "RTP stream identifiers cannot exceed 16 ASCII characters.");
		foreach (var character in rid)
			if (character is < (char)0x21 or > (char)0x7E)
				throw new ArgumentException("RTP stream identifiers must contain printable ASCII characters only.", nameof(rid));
		if (quality is < 0 or > 100)
			throw new ArgumentOutOfRangeException(nameof(quality), "Video stream quality must be between 0 and 100.");
		if (maxFramerate is <= 0)
			throw new ArgumentOutOfRangeException(nameof(maxFramerate), "Maximum frame rate must be positive when specified.");
		if (maxBitrate is <= 0)
			throw new ArgumentOutOfRangeException(nameof(maxBitrate), "Maximum bitrate must be positive when specified.");

		this.Rid = rid;
		this.Quality = quality;
		this.MaxFramerate = maxFramerate;
		this.MaxResolution = maxResolution;
		this.MaxBitrate = maxBitrate;
	}

	/// <summary>
	///     Gets the RTP stream identifier for this layer.
	/// </summary>
	public string Rid { get; }

	/// <summary>
	///     Gets the requested layer quality from 0 through 100.
	/// </summary>
	public int Quality { get; }

	/// <summary>
	///     Gets the maximum frame rate in frames per second, when specified.
	/// </summary>
	public int? MaxFramerate { get; }

	/// <summary>
	///     Gets the maximum frame resolution, when specified.
	/// </summary>
	public VoiceVideoResolution? MaxResolution { get; }

	/// <summary>
	///     Gets the maximum bitrate in bits per second, when specified.
	/// </summary>
	public int? MaxBitrate { get; }
}

/// <summary>
///     Describes the fixed maximum resolution offered for a video layer.
/// </summary>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public sealed record VoiceVideoResolution(int Width, int Height)
{
	/// <summary>
	///     Validates that both dimensions are positive.
	/// </summary>
	public void Validate()
	{
		if (this.Width <= 0)
			throw new ArgumentOutOfRangeException(nameof(this.Width), "Video resolution width must be positive.");
		if (this.Height <= 0)
			throw new ArgumentOutOfRangeException(nameof(this.Height), "Video resolution height must be positive.");
	}
}
