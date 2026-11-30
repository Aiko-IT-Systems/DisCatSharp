using Newtonsoft.Json.Linq;

using DisCatSharp.Common.Utilities;

namespace DisCatSharp.EventArgs;

/// <summary>
///     Carries a raw stream Gateway dispatch to internal client extensions.
/// </summary>
internal sealed class InternalStreamGatewayEventArgs : AsyncEventArgs
{
	/// <summary>
	///     Initializes a new instance of the <see cref="InternalStreamGatewayEventArgs"/> class.
	/// </summary>
	/// <param name="eventName">The lower-case Gateway dispatch name.</param>
	/// <param name="payload">The original dispatch data object.</param>
	public InternalStreamGatewayEventArgs(string eventName, JObject payload)
	{
		this.EventName = eventName;
		this.Payload = payload;
	}

	/// <summary>Gets the lower-case Gateway dispatch name.</summary>
	public string EventName { get; }

	/// <summary>Gets the raw stream Gateway payload.</summary>
	public JObject Payload { get; }
}
