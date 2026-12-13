# Coding plan: `Assertions.Web.Xunit` (native xUnit integration)

- **Status:** Ready to be picked up by another implementer (human or coding model) with no prior context from the design discussion.
- **Authority:** the design document `docs/design/native-integrations.md` is the source of truth. Where this plan marks something **proposed**, the implementer follows the proposal but flags disagreements instead of silently inventing alternatives.
- **Scope of this plan:** xUnit is the first native flavour to ship. Everything here is concrete enough to implement MVP (Milestone 1) end to end; Milestone 2 items are enumerated with naming proposals and one open design decision.

---

## 1. Required reading (in order)

| # | File | Why |
|---|---|---|
| 1 | `CONVENTIONS.md` | The repository's laws: multi-flavour compilation model, file layout, test conventions, style, dependencies, build commands. Read it whole. |
| 2 | `docs/design/native-integrations.md` | The design: principles P1–P4, decisions D1–D12, the naming/stem table, §4 (content re-readability invariant), §8.2 (analyzers), §13 (sequencing). |
| 3 | `src/Shouldly.Web/**` | The template package: csproj shape, `GlobalUsings.cs`, `Properties/AssemblyInfo.cs`, the failure boundary (`Internal/ShouldlyWebFailure.cs`, `Internal/ResponseGuard.cs`), flat `void` extension style, `[DebuggerNonUserCode]`/`[DebuggerStepThrough]`/`[ShouldlyMethods]` conventions. |
| 4 | `src/Assertions.Web.Shared/**` | The source-shared helpers this package reuses: `HttpResponseMessageExtensions` (`ReadContentAsString`, `TryReadModel`, header helpers), `HttpContentExtensions` (`ReadAsAsync` — the stream-reset invariant), `TaskExtensions.ExecuteInDefaultSynchronizationContext`, `Guard`, the `CallerArgumentExpressionAttribute` polyfill. |
| 5 | `src/FluentAssertions.Web/HttpStatusCodeAssertions.cs` | The complete status-code assertion set (rename `Be`→`Is` for the xUnit surface). |
| 6 | `test/Shouldly.Web.Tests/**`, `test/Sample.Api.Shouldly.Tests/**` | The spec structure and the end-to-end fixture to mirror. |
| 7 | `readme.md` (sections "Package reference", "End-to-end example", "Prompt for AI agents and rapid test authoring") | What the docs must cover (D12); the AI prompt to extend. |
| 8 | `eng/ReleasePackages.props`, `Directory.Packages.props`, `appveyor.yml`, `build/Test-PackageDocumentation.ps1`, `FluentAssertions.Web.slnx` | Release topology, central package management, CI, doc validation, solution membership. |

## 2. Environment and non-negotiables

- Build/test baseline: `dotnet restore`, then `dotnet build FluentAssertions.Web.slnx -c Release` (must be **warning-clean**: `CS8600;CS8602;CS8603;CS1591;CS1573` are errors), then `dotnet test` from the repo root (**all** flavours × `net10.0;net11.0`).
- All `src/` projects target `netstandard2.0`; `LangVersion=latest`; `Nullable=enable`; full XML docs on every public member (`GenerateDocumentationFile=True`).
- Style: CRLF, 4 spaces, file-scoped namespaces, no records / primary constructors / collection expressions / local functions in `src/` (CONVENTIONS.md §11).
- Do **not** edit the link-compiled flavour trees (`src/FluentAssertions.Web.v8/`, `src/AwesomeAssertions.Web/`, …) — they are generated views of `src/FluentAssertions.Web/`.
- Git: branch `features/<topic>` off `master`, short imperative commit subjects, no body (CONVENTIONS.md §14). The design PR (#208, `features/native-integrations-design`) may still be unmerged; implement on a branch created from it (or after its merge).

## 3. Locked decisions (do not re-litigate)

| Topic | Decision | Where |
|---|---|---|
| Package ID | `Assertions.Web.Xunit`, version `1.0.0` (proposed; ask if a `-preview.1` is preferred) | D1 |
| API shape | Flat `void` extension methods on `HttpResponseMessage`; no chaining, no `.And`, no assertion objects | D2, P4 |
| Naming | Stems `Is<Status>`, `Has…`, `MatchesContent`, `IsEquivalentTo`, `Satisfies` — inflected per host grammar (table below) | D3 |
| Exception | **Zero xunit dependency.** Own `public sealed class HttpAssertFailedException : Exception, IAssertionException` + `public interface IAssertionException { }` in the `Assertions.Web.Xunit` namespace. xUnit v3 name-matches the interface (any namespace) → `FailureCause.Assertion`; v2 needs no special type. Never reference `xunit.assert`/`xunit.v3.assert` from the package (they export `Xunit.Assert`; the other generation would get an ambiguous `Assert`) | D8 (amended), §5.1 E |
| Namespaces | Extension classes in the **`Xunit` namespace** (visible with the existing `using Xunit;` — the FA/Shouldly precedent of extending the framework's namespace); exception + marker interface in `Assertions.Web.Xunit` | plan decision |
| Enrichment | Every failure message ends with the full conversation dump via `response.Format(AssertionsWebConfig.ResponseFormatterOptions)`; nested dumps suppressed by an `AsyncLocal` depth counter | D6, P2 |
| Deserialization | Reuse `TryReadModel`; sync-over-async via `ExecuteInDefaultSynchronizationContext`; no public async assertions | D7, P2 |
| `Satisfies` semantics | General-purpose C# escape hatch; catch **any** exception in the callback and report its text (never let it escape as a test crash); multi-condition overload reports every failing condition | D11, design doc §1 |
| Scope | MVP first, parity second (§4, §6); `givenModelStructure` is **not** shipped (D9) | D9 |

xUnit stems (the D3 matrix, xUnit column):

| Stem | xUnit member |
|---|---|
| status 200 | `Is200Ok()` |
| status ranges | `Is1XXInformational()`, `Is2XXSuccessful()`, `Is3XXRedirection()`, `Is4XXClientError()`, `Is5XXServerError()` |
| exact status | `IsHttpStatusCode(HttpStatusCode expected)` |
| header presence | `HasHeader(name)` |
| header pattern | `HasHeaderMatching(name, wildcard)` |
| header value(s) | `HasHeaderWithValue(name, value)`, `HasHeaderWithValues(name, values)` |
| raw body text | `MatchesContent(wildcard)` |
| empty body | `IsEmpty()` |
| escape hatch | `Satisfies<TModel>(Action<TModel>)`, `Satisfies<TModel>(Action<TModel>[])`, `Satisfies<TModel>(Func<TModel, Task>)`, plus the same shapes on the response itself (`Satisfies(Action<HttpResponseMessage>)`, …) |
| whole-body equivalence | `IsEquivalentTo(expected)` — **Milestone 2, with an open implementation decision (§6 gap 1)** |

## 4. Work plan (phases)

### Phase 0 — Baseline

| Task | Done when |
|---|---|
| `dotnet build FluentAssertions.Web.slnx -c Release` and `dotnet test` from the repo root | Green baseline recorded (note: test run covers all existing flavours × net10.0/net11.0) |

### Phase 1 — Promote the failure boundary into shared source (the only change to existing packages)

| Task | Files | Details |
|---|---|---|
| Add the framework-agnostic failure core | `src/Assertions.Web.Shared/HttpAssertionFailure.cs` (new) | Internal static class: `SuppressDump()` scope (`AsyncLocal<int>` depth), `AppendDump(HttpResponseMessage)` honoring suppression, `Rethrow(HttpResponseMessage, Action, Func<Exception, Exception> enrich)` (run the native assertion with dumps suppressed; on exception rethrow the enriched native exception with the dump appended once), numbered failure-list formatting, deserialization-failure message helper. Model it directly on `ShouldlyWebFailure.Rethrow`/`SuppressDump`. |
| Refactor Shouldly.Web to delegate | `src/Shouldly.Web/Internal/ShouldlyWebFailure.cs` | Keep the public behavior byte-identical: Shouldly-specific message layout stays in Shouldly.Web; only the suppression/append plumbing moves. |
| Regression guard | `test/Shouldly.Web.Tests/Internal/FailureMessageLayoutTests.cs` + full `dotnet test` | Every existing failure message unchanged; all flavours green. |

### Phase 2 — The package

| Task | Files | Details |
|---|---|---|
| csproj | `src/Assertions.Web.Xunit/Assertions.Web.Xunit.csproj` (new) | Template = `src/Shouldly.Web/Shouldly.Web.csproj`: `<Version>1.0.0</Version>`, `PackageReference Include="System.Text.Json"`, `ProjectReference Assertions.Web` `PrivateAssets="all"`, `ProjectReference HttpMessageFormatter`, `Import Assertions.Web.Shared.props`, the `CopyProjectReferencesToPackage` target, `Readme.md` packed. **No xunit PackageReference.** `PackageTags` include `xunit;httpresponsemessage;assertionsweb;unit;unittest;integration;integrationtest;functionaltest`. |
| Assembly info | `src/Assertions.Web.Xunit/Properties/AssemblyInfo.cs` (new) | `[assembly: InternalsVisibleTo("Assertions.Web.Xunit.Tests")]` |
| Usings | `src/Assertions.Web.Xunit/GlobalUsings.cs` (new) | `System`, `System.Net`, `System.Net.Http`, `System.Text`, `System.Threading.Tasks`, `Assertions.Web` |
| Exception + marker | `src/Assertions.Web.Xunit/HttpAssertFailedException.cs` (new) | `public interface IAssertionException { }` (marker, XML-documented: name-matched by xUnit v3) and `public sealed class HttpAssertFailedException : Exception, IAssertionException` with the usual constructors. |
| Status assertions | `src/Assertions.Web.Xunit/HttpStatusCodeXunitExtensions.cs` (new) | Static class, `[DebuggerNonUserCode]`, `namespace Xunit;`. Methods: the five range assertions + `Is100Continue`…`Is308PermanentRedirect` (mirror the complete set in `src/FluentAssertions.Web/HttpStatusCodeAssertions.cs`, renaming `Be`→`Is`) + `IsHttpStatusCode(HttpStatusCode)`. Each: null-guard via a shared `ResponseGuard` (local copy of Shouldly.Web's), then check, then `throw new HttpAssertFailedException(message + dump)`. |
| Header assertions | `src/Assertions.Web.Xunit/HeadersXunitExtensions.cs` (new) | `HasHeader`, `HasHeaderMatching`, `HasHeaderWithValue`, `HasHeaderWithValues` — use the shared header helpers (`GetHeaders`/`GetHeaderValues`), case-insensitive names; wildcard matching via the shared `WildcardMatch` (see Shouldly.Web). |
| Content assertions | `src/Assertions.Web.Xunit/ContentXunitExtensions.cs` (new) | `MatchesContent(wildcard)` (raw text, shared `ReadContentAsString`), `IsEmpty()` (body null or empty). **Not** `IsEquivalentTo` yet (Milestone 2, gap 1). |
| Satisfy | `src/Assertions.Web.Xunit/SatisfyXunitExtensions.cs` (new) | All overloads from the stems table. Deserialization via `TryReadModel`; failures via the shared `HttpAssertionFailure.Rethrow`; multi-condition runs each `Action<T>` as its own condition inside suppression and reports every failure numbered; unexpected exceptions captured with their text (design doc §1 contract). |
| Internal helpers | `src/Assertions.Web.Xunit/Internal/ResponseGuard.cs`, `Internal/XunitWebFailure.cs` (new) | `[DebuggerStepThrough]` (no `StackTraceHidden` — not in netstandard2.0). `XunitWebFailure` builds the message templates below and calls the shared `HttpAssertionFailure`. |
| Package README | `src/Assertions.Web.Xunit/Readme.md` (new) | See Phase 5 (D12) — write it with the package. |

### Phase 3 — Specs and the v2 smoke project

| Task | Files | Details |
|---|---|---|
| Central pins | `Directory.Packages.props` | Add `xunit.v3` (verify latest stable at implementation time; 4.0.3 as of this writing) and reuse the existing `xunit` 2.9.3, `xunit.runner.visualstudio` 4.0.1, `Microsoft.NET.Test.Sdk` 18.12.0 pins. |
| Spec project | `test/Assertions.Web.Xunit.Tests/` (new) | Runs under xUnit v3. TFMs come from `test/Directory.Build.props` (`net10.0;net11.0`). Spec files per area (`HttpStatusCodeXunitExtensionsSpecs`, `HeadersXunitExtensionsSpecs`, `ContentXunitExtensionsSpecs`, `SatisfyXunitExtensionsSpecs`), `When_<situation>_it_should_<expectation>` names, `using var subject = new HttpResponseMessage { … }` construction (CONVENTIONS.md §8). Four cases per assertion adapted from the repo pattern: success; failure message contains the key fragments **and** the conversation dump; argument guards (`ArgumentNullException`); null subject. Meta-assertions use **xUnit's own asserts** (`Assert.Throws<HttpAssertFailedException>`, `Assert.Contains(fragment, ex.Message)`), not FluentAssertions. Include the double-read spec: one response asserted twice (design doc §4 invariant). |
| v2 smoke project | `test/Assertions.Web.Xunit.v2.Smoke/` (new) | Runs under xunit 2.9.3 (the installed-base majority). Proves: the package works with zero xunit dependency, `Assert.*` inside a test compiles **without ambiguity**, and a failing assertion message carries the dump. This project is the proof of D8. |
| Solution membership | `FluentAssertions.Web.slnx` | Add both projects. |

### Phase 4 — End-to-end sample

| Task | Files | Details |
|---|---|---|
| E2E project | `test/Sample.Api.Xunit.Tests/` (new) | Mirror `test/Sample.Api.FluentAssertions.Tests/` (fixture `IClassFixture<WebApplicationFactory<Program>>`, same Arrange/Act), asserting with the new package: `Is201Created`, `HasLocationMatching`, `HasHeaderMatching`, `IsEquivalentTo`… — using the MVP surface plus `Satisfies`. This is the realistic-use proof and feeds the README example. |

### Phase 5 — Release topology and documentation (D12)

| Task | Files | Details |
|---|---|---|
| Release manifest | `eng/ReleasePackages.props` | New `ReleasePackage`: `ProjectPath="src/Assertions.Web.Xunit/Assertions.Web.Xunit.csproj"`, `WatchDirectories="src/Assertions.Web.Xunit;src/Assertions.Web;src/Assertions.Web.Shared"`, `WatchFiles="Directory.Packages.props;src/Directory.Build.props"`, `DependsOn="HttpMessageFormatter"` (mirror the Shouldly.Web entry). |
| CI | `appveyor.yml` | Add the new packable project to `artifacts` **and** `deploy`, mirroring Shouldly.Web. |
| Package README | `src/Assertions.Web.Xunit/Readme.md` | D12 checklist: install command; `using Xunit;` note (extensions are in the `Xunit` namespace); the full xUnit stem table; a complete copy-pasteable fixture (Arrange/Act/Assert); a real `dotnet test` failure output showing the dump; `Satisfies` semantics; `AssertionsWebConfig` configuration; the note "these methods throw `HttpAssertFailedException` — do not use them inside `Assert.True`"; and a flavour-specific AI prompt block. |
| Root docs | `readme.md`, `docs/Assertions.Web/Readme.md` | Add the xUnit row to the package table + quick start + an end-to-end xUnit example; extend the "Prompt for AI agents and rapid test authoring" section with an xUnit rule block (flat void calls, no chaining, `Satisfies` instead of manual deserialization, one flavour per project). |
| Doc validation | `build/Test-PackageDocumentation.ps1` | Must pass for the new package. |

## 5. Proposed failure-message templates (use verbatim unless a maintainer overrides)

All messages end with the formatter's dump (which itself prints "The HTTP response was:" and "The originating HTTP request was:" sections); suppression applies inside `Satisfies`.

| Case | Template |
|---|---|
| Null subject | `Expected a response to assert, but found <null>.` (no dump — `ResponseGuard` precedent) |
| Status mismatch | `Expected response to be HttpStatusCode.OK {value: 200}, but found HttpStatusCode.Created {value: 201}.` |
| Header not found | `Expected response to contain the HTTP header "X-Correlation-ID", but no such header was found in the actual response.` |
| Header pattern mismatch | `Expected response to contain the HTTP header "X-Correlation-ID" having a value matching "*-*", but there was no match.` |
| Deserialization failure | `Expected response to have a content equivalent to a model of type {T}, but the JSON representation could not be parsed, as the operation failed with the following message: {serializer message}.` |
| Satisfies failure | `Expected response to satisfy one or more model assertions, but it wasn't:` + numbered list (`Error 1 …`, `Error 2 …`) |
| Unexpected exception in a Satisfies callback | `Expected to successfully verify an assertion, but the following exception occurred: {ex}` (design doc §1 contract) |

## 6. Gaps covered by this plan

| # | Gap | Resolution in this plan |
|---|---|---|
| 1 | **D8 × D10 conflict:** the zero-dependency exception means the package cannot call xUnit's `Assert.Equivalent` — `IsEquivalentTo` has no engine to delegate to | **Deferred to Milestone 2.** MVP body assertions are `Satisfies` + `MatchesContent` + `IsEmpty`. For M2, decide between (recommended) a small in-package object-graph comparer over the deserialized CLR model (matching the family contract "unmapped JSON properties are not compared", strict by default, no options) or dropping `IsEquivalentTo` from xUnit. **Amend D10 of the design doc when decided.** |
| 2 | Extensions-namespace choice (design doc silent) | Extensions in the `Xunit` namespace (FA/Shouldly precedent: framework's own namespace, no extra `using`); exception + marker in `Assertions.Web.Xunit`. |
| 3 | Message templates | Proposed verbatim in §5. |
| 4 | Package version | `1.0.0` (proposed; ask about `-preview.1`). |
| 5 | v2 installed-base risk | The Phase 3 v2 smoke project is the proof, and the reason D8 went zero-dependency (ambiguous `Xunit.Assert`). |
| 6 | Parity naming for M2 (not in the design doc) | Proposals to confirm on review — status negation: `IsNotHttpStatusCode(HttpStatusCode)`, `IsNot1XXInformational()`…`IsNot5XXServerError()`; headers: `HasNoHeader(name)`, `HasEmptyHeader(name)`, `HasNonEmptyHeader(name)`; validation: `HasError(field, wildcardMessage)`, `OnlyHasError(field, wildcardMessage)`, `HasNoError(field)`, `HasErrorMessage(wildcard)`; location: `HasLocation()`, `HasLocationMatching(wildcard)`. |
| 7 | Analyzer/attribute hygiene | `[DebuggerNonUserCode]` on extension classes; `[DebuggerStepThrough]` on internal helpers; no `StackTraceHidden` on netstandard2.0. |
| 8 | Spec meta-assertions | Use xUnit's own asserts in the spec project (no FA dependency in the new test projects). |
| 9 | Non-seekable content streams | Known quirk, not this plan's job: `ReadAsAsync` seeks unconditionally; a non-seekable custom stream surfaces as a "JSON could not be parsed" failure (design doc §4). Do not "fix" it here. |

## 7. Done criteria

- [ ] `dotnet build FluentAssertions.Web.slnx -c Release` warning-clean.
- [ ] `dotnet test` from the repo root green for **all** projects × `net10.0;net11.0`, including the new spec, smoke and e2e projects.
- [ ] The v2 smoke project compiles and passes (no ambiguous `Assert`).
- [ ] Every public member has `[CustomAssertion]`-equivalent treatment: XML docs, guards, and the four-case spec pattern.
- [ ] A deliberately-failing spec shows the full request/response dump in the message (assert on dump fragments).
- [ ] `build/Test-PackageDocumentation.ps1` passes for the new package.
- [ ] `dotnet pack` produces the nupkg with the bundled `Assertions.Web.dll` (same structure as Shouldly.Web's package).
- [ ] `eng/ReleasePackages.props`, `appveyor.yml`, `FluentAssertions.Web.slnx`, `Directory.Packages.props` updated.
- [ ] Package README + root readme updates per D12; AI-prompt block added.
- [ ] Design doc amended where this plan required it (gap 1, if M2 lands in the same change; otherwise a note linking the M2 decision).
