---
name: use-discatsharp
description: Build, explain, migrate, or troubleshoot Discord applications using DisCatSharp or its official Extensions. Use for package selection, C# API and overload lookup, events, intents, commands, interactivity, hosting, OAuth, Social SDK, lobbies, Lavalink, and voice.
license: MIT
---

# Use DisCatSharp

## Find enough evidence to answer

1. When a project is available, identify the referenced packages or projects, resolved versions, target framework, and hosting model as relevant. Restored assets identify what NuGet actually resolved. If the referenced source or package metadata answers the question, stop the lookup there. Ask for a version only if it materially changes the answer and cannot be inferred from the project.
2. When more library evidence is needed, use the DisCatSharp documentation MCP if connected. Start with `find_symbol` for a named API or overload, or `search` for a feature or workflow. Both cover the main and Extensions corpora by default. Set `corpus` to `main` or `extensions` when the owner is known.
3. Fetch the selected result by its returned `symbol:` or `document:` ID for full documentation. If the fetched record answers the question, stop there. Use `get_source` only when implementation details matter, using the repository-relative `sourcePath` and a bounded range from the fetched symbol's metadata. Preserve the selected overload's exact signature and URL.

The MCP describes the current documentation build. Verify that a documented API applies to the user's referenced version before using it. See [module routing](references/modules.md) when choosing a package and [lookup fallbacks](references/evidence-and-fallbacks.md) when MCP is unavailable, a result is missing, or versions disagree.

For Discord payloads, permissions, intents, Gateway events, rate limits, or other platform rules, consult the official Discord docs or the official Discord MCP at `https://docs.discord.com/mcp` if connected. Distinguish Discord's contract from DisCatSharp's representation.

## Produce an answer

- Use verified DisCatSharp names, namespaces, and signatures. A similarly named API from DSharpPlus, Discord.Net, or Pycord is insufficient evidence.
- When code is requested, give a minimal compile-ready example for the project's version and hosting model. Include the required registration, auth, intents, and lifecycle details. Keep ApplicationCommands and CommandsNext examples in their own command model. Preserve async and cancellation.
- Call out relevant version requirements, feature gates, or migration impact. For event questions, account for partial caches and concurrent user handlers by default. For interactions, account for the initial response deadline and follow-ups.
- Link the relevant page or exact overload when available. If the evidence runs out, state what remains unverified.
