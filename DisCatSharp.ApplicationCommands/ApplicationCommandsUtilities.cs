using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

using DisCatSharp.ApplicationCommands.Context;

using Microsoft.Extensions.Logging;

namespace DisCatSharp.ApplicationCommands;

/// <summary>
///     Provides a set of utility methods for application commands.
/// </summary>
public static class ApplicationCommandsUtilities
{
	/// <summary>
	///     Whether this module is a candidate type.
	/// </summary>
	/// <param name="type">The type.</param>
	/// <param name="logger">The optional debug logger for this client.</param>
	internal static bool IsModuleCandidateType(this Type type, ILogger? logger = null)
		=> type.GetTypeInfo().IsModuleCandidateType(logger);

	/// <summary>
	///     Whether this module is a candidate type.
	/// </summary>
	/// <param name="ti">The type info.</param>
	/// <param name="logger">The optional debug logger for this client.</param>
	internal static bool IsModuleCandidateType(this TypeInfo ti, ILogger? logger = null)
	{
		logger?.LogDebug("Checking type {name}", ti.FullName);
		// check if compiler-generated
		if (ti.GetCustomAttribute<CompilerGeneratedAttribute>(false) != null)
			return false;

		// check if derives from the required base class
		var tmodule = typeof(ApplicationCommandsModule);
		var timodule = tmodule.GetTypeInfo();
		if (!timodule.IsAssignableFrom(ti))
		{
			logger?.LogDebug("Not assignable from type");
			return false;
		}

		// check if anonymous
		if (ti.IsGenericType && ti.Name.Contains("AnonymousType") && (ti.Name.StartsWith("<>", StringComparison.Ordinal) || ti.Name.StartsWith("VB$", StringComparison.Ordinal)) && (ti.Attributes & TypeAttributes.NotPublic) == TypeAttributes.NotPublic)
		{
			logger?.LogDebug("Anonymous");
			return false;
		}

		// check if abstract, or not a class
		if (!ti.IsClass || ti.IsAbstract)
			return false;

		// check if delegate type
		var tdelegate = typeof(Delegate).GetTypeInfo();
		if (tdelegate.IsAssignableFrom(ti))
		{
			logger?.LogDebug("Delegated");
			return false;
		}

		logger?.LogDebug("Checking qualifying methods");
		// qualifies if any method or type qualifies
		return ti.DeclaredMethods.Any(xmi => xmi.IsCommandCandidate(out _, logger)) || ti.DeclaredNestedTypes.Any(xti => xti.IsModuleCandidateType(logger));
	}

	/// <summary>
	///     Whether this is a command candidate.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="parameters">The parameters.</param>
	/// <param name="logger">The optional debug logger for this client.</param>
	internal static bool IsCommandCandidate(this MethodInfo method, out ParameterInfo[] parameters, ILogger? logger = null)
	{
		parameters = null;
		// check if exists
		if (method == null)
		{
			logger?.LogDebug("Not existent");
			return false;
		}

		logger?.LogDebug("Checking method {name}", method.Name);

		// check if non-public, abstract, a constructor, or a special name
		if (method.IsAbstract || method.IsConstructor || method.IsSpecialName)
		{
			logger?.LogDebug("abstract, constructor or special name");
			return false;
		}

		// check if appropriate return and arguments
		parameters = method.GetParameters();
		if (parameters.Length == 0 || (parameters.First().ParameterType != typeof(ContextMenuContext) && parameters.First().ParameterType != typeof(InteractionContext)) || method.ReturnType != typeof(Task))
		{
			logger?.LogDebug("Missing first parameter with type ContextMenuContext or InteractionContext");
			return false;
		}

		logger?.LogDebug("Qualifies");
		// qualifies
		return true;
	}
}
