---
name: maintain-discatsharp
description: Contribute to the DisCatSharp repository. Use for library source changes, API and payload reviews, command synchronization, Gateway and REST fixes, analyzer changes, tests, DocFX, and release work.
license: MIT
---

# Maintain DisCatSharp

Follow the target checkout's root `AGENTS.md` and `CONTRIBUTING.md`. Confirm the branch and working tree, preserve existing edits, and use live source as evidence. For unfamiliar areas, start with the [repository map](references/repository-map.md).

## Trace the change

Follow new or changed public data through the paths it actually uses:

- Parse and map incoming data. Check defaults, validation, and wire serialization, including when `Optional<T>` omits a field.
- Find every copy or reconstruction, including builders, clones, localization, and hosted configuration.
- Check whether equality, synchronization, or cache updates must see the new value.
- Find existing tests, examples, and analyzers that encode the old behavior.

Check Discord's contract when it determines the payload or permissions. For Gateway events, use the identity and state supplied in the dispatch. Distinguish cache update order, user handler order, and REST bucket order.

## Verify and document

Use the [validation matrix](references/validation-matrix.md) to choose checks for the touched areas. Use the checkout's current build targets. Review the final diff and working tree, and report which checks ran.

For API or behavior changes, update XML documentation and relevant guides or migration notes. When regenerating docs, retain the resulting changes to tracked DocFX files and review them with the rest of the change. Follow the repository's release note and workflow guidance for release work.
