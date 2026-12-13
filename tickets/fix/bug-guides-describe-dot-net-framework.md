description: The user and developer guides tell the reader that the product is built on an old Microsoft runtime that this release no longer uses, which could lead someone to install the wrong thing before trying to run it.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/users-guide/architectural-overview.md, docs/users-guide/deploying-the-windows-client.md, docs/users-guide/troubleshooting.md, docs/developers-guide/d4-catalog.md, docs/developers-guide/dataphor-product-anatomy.md, docs/developers-guide/form-automation.md, docs/developers-guide/presentation-overview.md
repro: static
severity: edge-case
likelihood: normal-use
tradeoffs: Most of the fourteen sentences are background prose that nobody acts on, the replacement wording is a judgement call on each page, and a maintainer may reasonably wait until someone is editing these pages for a larger reason rather than spend a pass on a name change.
----
## What is wrong

The converted guides were written for release 3.x, which ran on the Microsoft .NET Framework. This release runs on .NET 10, and the .NET Framework does not enter into it at all - the root `AGENTS.md` records that there is no .NET Framework build and that the only prerequisite is the .NET 10 SDK.

The phrase `.NET Framework` survives **14 times across 7 pages** of the two guides, measured 2026-12-08:

```
grep -rc "\.NET Framework" docs/users-guide/*.md docs/developers-guide/*.md
```

| Page | Occurrences |
|---|---|
| `docs/users-guide/architectural-overview.md` | 1 line, 3 sentences |
| `docs/users-guide/deploying-the-windows-client.md` | 2 |
| `docs/users-guide/troubleshooting.md` | 1 |
| `docs/developers-guide/d4-catalog.md` | 2 |
| `docs/developers-guide/dataphor-product-anatomy.md` | 3 |
| `docs/developers-guide/form-automation.md` | 2 |
| `docs/developers-guide/presentation-overview.md` | 1 |

Only one has been read closely. `architectural-overview.md` says "The Dataphor product is built using the Microsoft .NET Framework", then describes what the .NET Framework provides, then says the platform can be extended using .NET Framework capabilities such as dynamic class loading. All three sentences are still true of .NET 10 with the name changed, so that page is a word swap. The other thirteen are unread and may not all be.

## Why it matters, and why it might not

The two that could cost a reader real time are the ones in `deploying-the-windows-client.md` and `troubleshooting.md`, because those are the pages someone reads while trying to make an installation work; being told to think about the .NET Framework there sends them to install a runtime this product does not use. The rest are background prose in chapters about the catalog, form automation and the presentation layer, where the name is scenery.

## How this was found

While working `bug-overview-diagram-shows-removed-client`, which edits `architectural-overview.md` for an unrelated reason. It was deliberately left out of that ticket: fixing one page and leaving six is the inconsistency the review of `docs-retire-removed-client-text` warned about, where a sweep driven by one page's text under-reports the class.

## What done would look like

Every surviving mention names the runtime this release actually uses, or the sentence is dropped where the point it was making no longer holds. Whoever takes this should read all fourteen rather than running a replace: a sentence that was true of the .NET Framework is not automatically true of .NET 10, and at least one of them is about dynamic class loading, which is a real capability the platform depends on and should be described accurately rather than renamed.

This is one more instance of the class `docs-retire-removed-client-text` recorded in its known gaps - the converted guides describe 3.x, and only the removed browser clients have been swept out so far. If a broader "make the guides describe 4.0" pass is ever planned, this ticket folds into it.
