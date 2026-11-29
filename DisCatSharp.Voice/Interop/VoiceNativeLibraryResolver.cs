using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DisCatSharp.Voice.Interop;

/// <summary>
///     Resolves native voice dependencies from the local runtimes folder when they are not surfaced via deps runtime targets.
/// </summary>
internal static class VoiceNativeLibraryResolver
{
	[ModuleInitializer]
	internal static void Initialize()
		=> NativeLibrary.SetDllImportResolver(typeof(VoiceNativeLibraryResolver).Assembly, Resolve);

	/// <summary>
	///     Resolves each import to the packaged library or the runtime's native search result.
	/// </summary>
	private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
	{
		if (!IsKnownLibrary(libraryName))
			return IntPtr.Zero;

		var fileName = GetPlatformFileName(libraryName);
		if (fileName is null)
			return IntPtr.Zero;

		var baseDirectory = AppContext.BaseDirectory;
		foreach (var candidate in GetCandidatePaths(baseDirectory, fileName))
		{
			if (!File.Exists(candidate))
				continue;

			if (NativeLibrary.TryLoad(candidate, out var handle))
				return ValidateLibrary(libraryName, handle);
		}

		// This overload searches the runtime paths without calling this import resolver again.
		if (libraryName == "libdave" && NativeLibrary.TryLoad(libraryName, assembly, searchPath, out var discovered))
			return ValidateLibrary(libraryName, discovered);

		if (libraryName == "libdave")
			throw new DllNotFoundException("Install the matching DisCatSharp.Voice.Natives package with libdave 1.3.0.");

		return IntPtr.Zero;
	}

	/// <summary>
	///     Checks the ABI of the selected libdave module before returning it to P/Invoke.
	/// </summary>
	private static IntPtr ValidateLibrary(string libraryName, IntPtr handle)
	{
		if (libraryName != "libdave"
		    || (NativeLibrary.TryGetExport(handle, "daveSessionAddRecognizedUser", out _)
		        && NativeLibrary.TryGetExport(handle, "daveSessionRemoveRecognizedUser", out _)))
			return handle;

		NativeLibrary.Free(handle);
		throw new EntryPointNotFoundException("The loaded libdave uses an incompatible ABI. Install the matching DisCatSharp.Voice.Natives package with libdave 1.3.0.");
	}

	private static bool IsKnownLibrary(string libraryName)
		=> string.Equals(libraryName, "libopus", StringComparison.Ordinal)
		   || string.Equals(libraryName, "libsodium", StringComparison.Ordinal)
		   || string.Equals(libraryName, "libdave", StringComparison.Ordinal);

	private static string? GetPlatformFileName(string libraryName)
	{
		if (OperatingSystem.IsWindows())
			return $"{libraryName}.dll";

		if (OperatingSystem.IsLinux())
			return $"{libraryName}.so";

		if (OperatingSystem.IsMacOS())
			return $"{libraryName}.dylib";

		return null;
	}

	private static string[] GetCandidatePaths(string baseDirectory, string fileName)
	{
		var rid = GetCurrentRuntimeIdentifier();
		return rid is null
			? [Path.Combine(baseDirectory, fileName)]
			:
			[
				Path.Combine(baseDirectory, fileName),
				Path.Combine(baseDirectory, "runtimes", rid, "native", fileName)
			];
	}

	private static string? GetCurrentRuntimeIdentifier()
	{
		if (OperatingSystem.IsWindows())
			return RuntimeInformation.ProcessArchitecture switch
			{
				Architecture.X64 => "win-x64",
				Architecture.X86 => "win-x86",
				Architecture.Arm64 => "win-arm64",
				_ => null
			};

		if (OperatingSystem.IsLinux())
			return RuntimeInformation.ProcessArchitecture switch
			{
				Architecture.X64 => "linux-x64",
				Architecture.Arm64 => "linux-arm64",
				_ => null
			};

		if (OperatingSystem.IsMacOS())
			return RuntimeInformation.ProcessArchitecture switch
			{
				Architecture.X64 => "osx-x64",
				Architecture.Arm64 => "osx-arm64",
				_ => null
			};

		return null;
	}
}
