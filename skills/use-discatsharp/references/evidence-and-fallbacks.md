# Evidence and fallbacks

## MCP unavailable

- Use public HTTP search at `https://docs.dcs.aitsys.dev/_search?q=<query>` and open the relevant result page. URL-encode the query. Add `corpus=main` or `corpus=extensions` to narrow by repository, or omit it to search both. The optional `module` parameter accepts the exact package name.
- Use [DisCatSharp](https://github.com/Aiko-IT-Systems/DisCatSharp) or [DisCatSharp.Extensions](https://github.com/Aiko-IT-Systems/DisCatSharp.Extensions) source at the matching tag or commit when current docs cannot establish behavior for the user's version. `discatsharp-ai.xml` is a generated context snapshot and may be stale.
- If local and public evidence are unavailable, give the documentation MCP URL (`https://docs.dcs.aitsys.dev/mcp`) if it helps. State which details could not be verified.

## Version conflict

If current documentation and the installed package disagree:

1. Answer for the installed version when local evidence is sufficient.
2. Identify the current documented behavior separately.
3. Recommend an upgrade only when it is actually needed for the requested feature.
4. Do not silently rewrite the user's code to a newer major or prerelease API.

## No result

- Retry with the owning type or a qualified name if the first query was ambiguous. Try the member name without trailing `()` if it failed to match, and preserve the selected overload in the answer.
- Search the conceptual topic if the member name may have changed. If no evidence supports an exact DisCatSharp API for the user's version, report that gap.
