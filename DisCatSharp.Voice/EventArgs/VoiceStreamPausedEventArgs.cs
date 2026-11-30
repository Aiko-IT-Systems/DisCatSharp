using System;

using DisCatSharp.EventArgs;

namespace DisCatSharp.Voice.EventArgs;

/// <summary>Contains the pause state reported for a Go Live stream.</summary>
public sealed class VoiceStreamPausedEventArgs : DiscordEventArgs
{
	/// <summary>Initializes a new stream pause event argument.</summary>
	/// <param name="provider">The Discord service provider.</param>
	internal VoiceStreamPausedEventArgs(IServiceProvider provider)
		: base(provider)
	{ }

	/// <summary>Gets whether Discord reports the stream as paused.</summary>
	public bool IsPaused { get; internal set; }
}
