# Coding plan: `Assertions.Web.MSTest` (native MSTest integration)

- **Status:** Ready to be picked up by another implementer (human or coding model) with no prior context from the design discussion.
- **Authority:** the design document `docs/design/native-integrations.md` is the source of truth. Where this plan marks something **proposed**, the implementer follows the proposal but flags disagreements instead of silently inventing alternatives.
- **Sequencing:** this is the third native flavour (after xUnit and NUnit). It **assumes Phase 1 of the xUnit plan is done** — the framework-agnostic failure boundary already lives in `src/Assertions.Web.Shared/HttpAssertionFailure.cs` (see [`native-integrations-xunit-plan.md`](native-integrations-xunit-plan.md) §4 Phase 1). If MSTest is implemented first, do that promotion first; this plan is otherwise self-contained.

---

## 1. Required reading (in order)

| # | File | Why |
|---|---|---|
| 1 | `CONVENTIONS.md` | The repository's laws: multi-flavour compilation model, file layout, test conventions, style, dependencies, build commands. Read it whole. |
| 2 | `docs/design/native-integrations.md` | The design: P1–P4, D1–D12, the stem table, §4 (content re-readability invariant), §8.1 (Assert.Scope interplay), §8.2 (analyzer cooperation, expected-first argument order), D8 (MSTest floor ≥ 4.3), D10 (equivalency delegates to `Assert.AreEquivalent`), D11 (condition-list `Satisfies`), §6.3 (recommended MSTest example), §13 (sequencing), §14 (Q1 casing, Q3/Q5 resolutions). |
| 3 | `src/Shouldly.Web/**` | The template package and the failure-boundary style (`ShouldlyWebFailure` now delegates to the shared `HttpAssertionFailure`). |
| 4 | `src/Assertions.Web.Shared/**` | Shared helpers: `TryReadModel`, `ReadContentAsString`, `GetHeaders`/`GetHeaderValues`, `WildcardMatch` (via Shouldly.Web precedent), `ExecuteInDefaultSynchronizationContext`, `Guard`, `HttpAssertionFailure`, the `CallerArgumentExpressionAttribute` polyfill. |
| 5 | `src/FluentAssertions.Web/HttpStatusCodeAssertions.cs`, `HeadersAssertions.cs`, `BadRequestAssertions.cs`, `LocationAssertions.cs` | The full assertion set to mirror (statuses, header semantics, validation errors, Location). |
| 6 | MSTest docs, "Create custom assertions with `Assert.That`" (`learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-writing-tests-assertions`) | The sanctioned `Assert.That` singleton hook pattern. |
| 7 | `test/Sample.Api.Shouldly.Tests/**` | The end-to-end fixture to mirror. |
| 8 | `readme.md` ("Package reference", "End-to-end example", "Prompt for AI agents and rapid test authoring") | What the docs must cover (D12). |
| 9 | `eng/ReleasePackages.props`, `Directory.Packages.props`, `appveyor.yml`, `build/Test-PackageDocumentation.ps1`, `FluentAssertions.Web.slnx` | Release topology, central package management, CI, doc validation, solution membership. |

## 2. Environment and non-negotiables

- Build/test baseline: `dotnet restore`, then `dotnet build FluentAssertions.Web.slnx -c Release` (**warning-clean**: `CS8600;CS8602;CS8603;CS1591;CS1573` are errors), then `dotnet test` from the repo root (**all** flavours × `net10.0;net11.0`).
- All `src/` projects target `netstandard2.0`; `LangVersion=latest`; `Nullable=enable`; full XML docs on every public member.
- Style: CRLF, 4 spaces, file-scoped namespaces, no records / primary constructors / collection expressions / local functions in `src/`.
- Do **not** edit the link-compiled flavour trees (`src/FluentAssertions.Web.v8/`, `src/AwesomeAssertions.Web/`, …).
- Git: branch `features/<topic>` off `master`, short imperative commit subjects, no body. The design PR (#208, `features/native-integrations-design`) may still be unmerged; implement on a branch created from it (or after its merge).

## 3. Locked decisions (do not re-litigate)

| Topic | Decision | Where |
|---|---|---|
| Package ID | `Assertions.Web.MSTest` (official casing), version `1.0.0` (proposed; ask if a `-preview.1` is preferred) | D1, Q1 |
| Framework floor | `MSTest.TestFramework` ≥ **4.3.0** (v3 not binary compatible; the 4.0.x line is deprecated legacy; `Assert.AreEquivalent` shipped in 4.3) | D8 (amended) |
| API shape | Extension methods on the **`Assert` instance**, invoked through the **`Assert.That` singleton**: `Assert.That.Is200Ok(response)`. No static helpers, no response-level extensions. | D2, P4 |
| Exception | **Exactly `AssertFailedException`** (`: UnitTestAssertException`) — never a custom type. This keeps `Assert.Scope()` collection working and covers MSTEST0058's throw-path. | D6, P3, §8.2 |
| Argument order | **Expected-first** where an expected/actual pair exists: `Assert.That.IsEquivalentTo(expected, response)`, `Assert.That.IsHttpStatusCode(HttpStatusCode.OK, response)`. Single-subject assertions take the response as their only natural argument. | §8.2 |
| Equivalency | `IsEquivalentTo` deserializes via `TryReadModel` into `expected.GetType()` and delegates the comparison to MSTest's `Assert.AreEquivalent` (catch its `AssertFailedException`, rethrow with family wording + dump — the shared `Rethrow` pattern). | D10 |
| Soft assertions | **Never** use `Assert.Scope()` internally (nested scopes throw `InvalidOperationException`). The multi-condition `Satisfies` overload is the library's soft-assertion story; it must not be combined with a user's `Assert.Scope()` (failures inside a scope lose the dump). Document the hard-failure-inside-scope behavior on the README. | D11, §8.1 |
| Enrichment | Every failure ends with the full conversation dump via `response.Format(AssertionsWebConfig.ResponseFormatterOptions)`; nested dumps suppressed by the shared `AsyncLocal` depth. | D6, P2 |
| Re-readability | Every body-reading assertion deserializes through `TryReadModel`/`ReadAsAsync` (the stream-reset invariant, design doc §4). Never read `Content` directly. | design §4 |
| Scope | Milestone 1 = statuses + headers + body equivalence + raw content + `Satisfies`. Milestone 2 = negations and the validation/Location surface (proposals in §6). `givenModelStructure` is **not** shipped. Structured `ExpectedText`/`ActualText` (4.4+) deferred (gap 2). | D9, §7 |

MSTest surface (Milestone 1):

| Stem | MSTest form |
|---|---|
| status 200 | `Assert.That.Is200Ok(response)` |
| status ranges | `Assert.That.Is1XXInformational(response)` … `Assert.That.Is5XXServerError(response)` |
| exact status | `Assert.That.IsHttpStatusCode(HttpStatusCode.OK, response)` |
| every specific status | `Assert.That.Is100Continue(response)` … `Assert.That.Is308PermanentRedirect(response)` (mirror `src/FluentAssertions.Web/HttpStatusCodeAssertions.cs`) |
| header presence | `Assert.That.HasHeader(response, name)` |
| header pattern | `Assert.That.HasHeaderMatching(response, name, wildcard)` |
| header value(s) | `Assert.That.HasHeaderWithValue(response, name, value)`, `Assert.That.HasHeaderWithValues(response, name, values)` |
| whole-body equivalence | `Assert.That.IsEquivalentTo(expected, response)` |
| raw body text | `Assert.That.MatchesContent(response, wildcard)` |
| empty body | `Assert.That.IsEmpty(response)` |
| escape hatch | `Assert.That.Satisfies<T>(response, model => …)`, `Assert.That.Satisfies(response, response => …)`, `Func<…, Task>` async overloads, and the condition-list overload `Assert.That.Satisfies<T>(response, Action<T>[])` (reports every failure) |

## 4. Work plan (phases)

### Phase 0 — Baseline

| Task | Done when |
|---|---|
| `dotnet build FluentAssertions.Web.slnx -c Release` and `dotnet test` from the repo root | Green baseline recorded; confirm `src/Assertions.Web.Shared/HttpAssertionFailure.cs` exists (xUnit plan Phase 1). |

### Phase 1 — The package

| Task | Files | Details |
|---|---|---|
| csproj | `src/Assertions.Web.MSTest/Assertions.Web.MSTest.csproj` (new) | Template = `src/Shouldly.Web/Shouldly.Web.csproj`: `<Version>1.0.0</Version>`, `PackageReference Include="MSTest.TestFramework"` (central pin `[4.3.0,5.0.0)`), `PackageReference Include="System.Text.Json"`, `ProjectReference Assertions.Web` `PrivateAssets="all"`, `ProjectReference HttpMessageFormatter`, `Import Assertions.Web.Shared.props`, the `CopyProjectReferencesToPackage` target, `Readme.md` packed. `PackageTags` include `mstest;httpresponsemessage;assertionsweb;unit;unittest;integration;integrationtest;functionaltest`. |
| Assembly info | `src/Assertions.Web.MSTest/Properties/AssemblyInfo.cs` (new) | `[assembly: InternalsVisibleTo("Assertions.Web.MSTest.Tests")]` |
| Usings | `src/Assertions.Web.MSTest/GlobalUsings.cs` (new) | `System`, `System.Net`, `System.Net.Http`, `System.Text`, `System.Threading.Tasks`, `Assertions.Web`, `Microsoft.VisualStudio.TestTools.UnitTesting` |
| Status assertions | `src/Assertions.Web.MSTest/HttpStatusCodeMstestExtensions.cs` (new) | Static class in the **`Microsoft.VisualStudio.TestTools.UnitTesting` namespace** (framework-namespace precedent, gap 7), `[DebuggerNonUserCode]`. Every method: `public static void Is200Ok(this Assert assert, HttpResponseMessage? response, string? message = null, [CallerArgumentExpression(nameof(response))] string? responseExpression = null)`. Body: null guard (below) → shared status logic (internal `StatusCodeExpectation` mirror of Shouldly.Web) → `throw new AssertFailedException(template + dump)`. Capture the expression even if the first release does not weave it into the message. |
| Header assertions | `src/Assertions.Web.MSTest/HeadersMstestExtensions.cs` (new) | `HasHeader`, `HasHeaderMatching`, `HasHeaderWithValue`, `HasHeaderWithValues` — shared `GetHeaders`/`GetHeaderValues` (case-insensitive names), shared `WildcardMatch` for patterns. |
| Content assertions | `src/Assertions.Web.MSTest/ContentMstestExtensions.cs` (new) | `MatchesContent` (shared `ReadContentAsString`), `IsEmpty` (body null/empty). `IsEquivalentTo(expected, response)`: null-guard response → `TryReadModel(expected.GetType())` → on failure throw the deserialization template → `HttpAssertionFailure.Rethrow(response, () => Assert.AreEquivalent(expected, model), enrich)` where `enrich` wraps the caught `AssertFailedException` under the family wording + dump (gap 4 of the NUnit plan's lesson applies: no nested `Assert.That`-style calls that fight soft assertions — `Rethrow` runs the native assert with dumps suppressed and rethrows the enriched native exception). |
| Satisfies | `src/Assertions.Web.MSTest/SatisfyMstestExtensions.cs` (new) | All overloads from the stems table, incl. the condition list. Implementation mirrors Shouldly.Web's `SatisfyShouldlyExtensions` against the shared `HttpAssertionFailure`: run each condition as its own unit under suppression, catch `AssertFailedException` (assertion failure) and **any** exception (captured as text per the design doc §1 contract), report every failure numbered, throw one `AssertFailedException` with the dump. |
| Internal helpers | `src/Assertions.Web.MSTest/Internal/ResponseGuard.cs`, `Internal/MstestWebFailure.cs` (new) | `[DebuggerStepThrough]` (no `StackTraceHidden` on netstandard2.0). `ResponseGuard`: null subject → `AssertFailedException` `Expected a response to assert, but found <null>.` (no dump); null *arguments* (assertion lambda, expected model) → `ArgumentNullException` via `Guard` (family precedent: subject failures are assertion failures, argument mistakes are programmer errors). `MstestWebFailure` builds the §5 templates. |
| Package README | `src/Assertions.Web.MSTest/Readme.md` (new) | See Phase 4 (D12). |

### Phase 2 — Specs and end-to-end

| Task | Files | Details |
|---|---|---|
| Central pins | `Directory.Packages.props` | Add `MSTest.TestFramework` `[4.3.0,5.0.0)` and `MSTest.TestAdapter` (verify latest at implementation time; ~4.5.x). Reuse `Microsoft.NET.Test.Sdk` 18.12.0. |
| Spec project | `test/Assertions.Web.MSTest.Tests/` (new) | `[TestClass]`/`[TestMethod]` classes; TFMs from `test/Directory.Build.props` (`net10.0;net11.0`). Spec files per area (`HttpStatusCodeMstestExtensionsSpecs`, `HeadersMstestExtensionsSpecs`, `ContentMstestExtensionsSpecs`, `SatisfyMstestExtensionsSpecs`), `When_<situation>_it_should_<expectation>` names, `using var subject = new HttpResponseMessage { … }` construction. Four cases per assertion adapted: success (`Assert.Throws<AssertFailedException>` absent — call directly in a try-free helper or `try { …; } catch { Assert.Fail }`); failure message contains key fragments **and** the conversation dump (`StringAssert.Contains`/`Assert.Contains` on `ex.Message`); argument guards (`Throws<ArgumentNullException>`); null subject. Meta-assertions use MSTest itself. |
| Specific specs | `test/Assertions.Web.MSTest.Tests/` | Must include: the double-read spec (one response asserted twice — design doc §4 invariant); the condition-list `Satisfies` spec (all failures reported, single dump); the **`Assert.Scope` spec** pinning that `Assert.That.…` failures are hard inside a scope and that a scope-collected failure does not carry the dump (suppress the `MSTESTEXP` diagnostic in that file only — the API is experimental); an async-`Satisfies` spec (bridge, no deadlock); an expected-first spec (`IsEquivalentTo(expected, response)` and `IsHttpStatusCode(HttpStatusCode.OK, response)` argument order documented by the tests themselves). |
| E2E project | `test/Sample.Api.MSTest.Tests/` (new) | Mirror `test/Sample.Api.FluentAssertions.Tests/` (fixture `IClassFixture<WebApplicationFactory<Program>>`, same Arrange/Act), asserting with the new surface: `Is201Created`, `HasLocationMatching`, `HasHeaderMatching`, `IsEquivalentTo`, a `Satisfies` block — feeds the README example. |
| Solution membership | `FluentAssertions.Web.slnx` | Add both projects. |

### Phase 3 — Release topology

| Task | Files | Details |
|---|---|---|
| Release manifest | `eng/ReleasePackages.props` | New `ReleasePackage`: `ProjectPath="src/Assertions.Web.MSTest/Assertions.Web.MSTest.csproj"`, `WatchDirectories="src/Assertions.Web.MSTest;src/Assertions.Web;src/Assertions.Web.Shared"`, `WatchFiles="Directory.Packages.props;src/Directory.Build.props"`, `DependsOn="HttpMessageFormatter"` (mirror Shouldly.Web). |
| CI | `appveyor.yml` | Add the new packable project to `artifacts` **and** `deploy`. |
| Doc validation | `build/Test-PackageDocumentation.ps1` | Must pass for the new package. |

### Phase 4 — Documentation (D12)

| Task | Files | Details |
|---|---|---|
| Package README | `src/Assertions.Web.MSTest/Readme.md` | D12 checklist: install command; `using Microsoft.VisualStudio.TestTools.UnitTesting;` (extensions are in that namespace — no extra using); the Milestone 1 stem table; the **`Assert.That` property vs `Assert.That(condition)` method distinction** (Microsoft's own docs flag it); the expected-first rule; a complete copy-pasteable fixture (Arrange/Act/Assert); a real `dotnet test` failure output showing the dump; the `Assert.Scope` rule (library assertions are hard inside scopes; use the `Satisfies` condition list for multi-failure); `Satisfies` semantics; `AssertionsWebConfig` configuration; a flavour-specific AI prompt block. |
| Root docs | `readme.md`, `docs/Assertions.Web/Readme.md` | Add the MSTest row to the package table + quick start + an end-to-end MSTest example; extend the "Prompt for AI agents and rapid test authoring" section with an MSTest rule block (`Assert.That.…` calls, expected-first comparisons, `Satisfies` instead of manual deserialization, one flavour per project). |

## 5. Proposed failure-message templates (use verbatim unless a maintainer overrides)

All messages end with the formatter's dump; suppression applies inside `Satisfies`.

| Case | Template |
|---|---|
| Null subject | `Expected a response to assert, but found <null>.` (no dump — `ResponseGuard` precedent) |
| Status mismatch | `Expected response to be HttpStatusCode.OK {value: 200}, but found HttpStatusCode.Created {value: 201}.` |
| Header not found | `Expected response to contain the HTTP header "X-Correlation-ID", but no such header was found in the actual response.` |
| Header pattern mismatch | `Expected response to contain the HTTP header "X-Correlation-ID" having a value matching "*-*", but there was no match.` |
| Deserialization failure | `Expected response to have a content equivalent to a model of type {T}, but the JSON representation could not be parsed, as the operation failed with the following message: {serializer message}.` |
| Equivalence differences | `Expected response to have a content equivalent to a model, but it has differences:` + the caught `Assert.AreEquivalent` message |
| Raw content | `Expected response to match the wildcard pattern {p} in its content, but …` |
| Empty body | `Expected response to have no content.` |
| Satisfies failure | `Expected response to satisfy one or more model assertions, but it wasn't:` + numbered list (`Error 1 …`, `Error 2 …`) |
| Unexpected exception in a Satisfies callback | `Expected to successfully verify an assertion, but the following exception occurred: {ex}` |

## 6. Gaps covered by this plan

| # | Gap | Resolution in this plan |
|---|---|---|
| 1 | **Version floor vs `AreEquivalent`** | `IsEquivalentTo` delegates to `Assert.AreEquivalent`, which shipped in 4.3; the 4.0.x line is deprecated legacy. Floor amended in D8 to **≥ 4.3.0** (design doc updated in this change). No deferred equivalence work — MSTest has its own engine. |
| 2 | **Structured `ExpectedText`/`ActualText` (4.4+)** | Deferred to M2 with a floor-raise decision; M1 messages are plain `AssertFailedException(message)`. |
| 3 | **`Assert.Scope()` interplay** | Spec-pinned behavior: library failures are hard inside scopes (no public hook exists — design §8.1); the condition list is the soft-assertion story; never combine the two; revisit when the API leaves experimental. Suppress `MSTESTEXP` in that spec file only. |
| 4 | **Analyzer cooperation** | Throwing `AssertFailedException` covers MSTEST0058's throw-path (verified in design §8.2); `MSTest.Analyzers` flows transitively via the `MSTest.TestFramework` dependency, so consumers get it with no work. Monitor MSTEST0064 for future flagging of sync custom asserts (follow-up, not this plan). The upstream enhancement for invocation-path recognition of `Assert.That.…` extensions remains a follow-up. |
| 5 | **Expression capture and message parameters** | Each extension captures the response expression via `[CallerArgumentExpression(nameof(response))]` (polyfill already in shared source). Message parameter is a single `string? message = null` — MSTest 4 removed `params object[]` from `Assert` APIs; do not reintroduce it. |
| 6 | **Parity naming for M2 (not in the design doc)** | Proposals to confirm on review — status negation: `Assert.That.IsNotHttpStatusCode(HttpStatusCode.OK, response)`, `IsNot1XXInformational(response)`…`IsNot5XXServerError(response)`; headers: `HasNoHeader(response, name)`, `HasEmptyHeader(response, name)`, `HasNonEmptyHeader(response, name)`; validation: `HasError(response, field, wildcardMessage)`, `OnlyHasError(response, field, wildcardMessage)`, `HasNoError(response, field)`, `HasErrorMessage(response, wildcard)`; Location: `HasLocation(response)`, `HasLocationMatching(response, pattern)`; body: `IsNotEmpty(response)`. |
| 7 | **Extensions namespace** | Extensions live in `Microsoft.VisualStudio.TestTools.UnitTesting` (framework-namespace precedent: FA → `FluentAssertions`, Shouldly → `Shouldly`, xUnit plan → `Xunit`), so the existing `using Microsoft.VisualStudio.TestTools.UnitTesting;` exposes `Assert.That.…` with no extra using. Internal helpers stay in `Assertions.Web.MSTest.Internal`. |
| 8 | **Null semantics** | Null subject → `AssertFailedException` (assertion failure, no dump); null arguments → `ArgumentNullException` via `Guard` (family precedent). |
| 9 | **Non-seekable content streams** | Known quirk, not this plan's job (design doc §4): `ReadAsAsync` seeks unconditionally; a non-seekable custom stream surfaces as a "JSON could not be parsed" failure. Do not "fix" it here. |

## 7. Done criteria

- [ ] `dotnet build FluentAssertions.Web.slnx -c Release` warning-clean.
- [ ] `dotnet test` from the repo root green for **all** projects × `net10.0;net11.0`, including the new spec and e2e projects.
- [ ] Every public member has XML docs; argument guards and the four-case spec pattern present.
- [ ] A deliberately-failing spec shows the full request/response dump in the message (assert on dump fragments).
- [ ] The `Assert.Scope` spec pins and documents the hard-failure-inside-scope behavior (with `MSTESTEXP` suppressed in that file only).
- [ ] The condition-list `Satisfies` spec proves all failures are reported with a single dump.
- [ ] The double-read spec passes (design doc §4 invariant).
- [ ] `build/Test-PackageDocumentation.ps1` passes for the new package.
- [ ] `dotnet pack` produces the nupkg with the bundled `Assertions.Web.dll` (same structure as Shouldly.Web's package).
- [ ] `eng/ReleasePackages.props`, `appveyor.yml`, `FluentAssertions.Web.slnx`, `Directory.Packages.props` updated.
- [ ] Package README + root readme updates per D12; AI-prompt block added; `Assert.That` property/method distinction and the expected-first rule stated.
- [ ] Design doc amended if any M2 decision landed here (gap 6) or the structured-props floor raise happened (gap 2).
