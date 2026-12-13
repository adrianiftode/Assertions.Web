# Coding plan: `Assertions.Web.NUnit` (native NUnit integration)

- **Status:** Ready to be picked up by another implementer (human or coding model) with no prior context from the design discussion.
- **Authority:** the design document `docs/design/native-integrations.md` is the source of truth. Where this plan marks something **proposed**, the implementer follows the proposal but flags disagreements instead of silently inventing alternatives.
- **Sequencing:** this is the second native flavour (after xUnit). It **assumes Phase 1 of the xUnit plan is done** — the framework-agnostic failure boundary already lives in `src/Assertions.Web.Shared/HttpAssertionFailure.cs` (see [`native-integrations-xunit-plan.md`](native-integrations-xunit-plan.md) §4 Phase 1). If NUnit is implemented first, do that promotion first; this plan is otherwise self-contained.

---

## 1. Required reading (in order)

| # | File | Why |
|---|---|---|
| 1 | `CONVENTIONS.md` | The repository's laws: multi-flavour compilation model, file layout, test conventions, style, dependencies, build commands. Read it whole. |
| 2 | `docs/design/native-integrations.md` | The design: P1–P4, D1–D12, the stem table, §4 (content re-readability invariant), D4 (C# 14 hooks for NUnit), D5 (constraints + escape hatch), D8 (version floors), D10 (equivalency delegates to `Is.EqualTo`), §6.2 (recommended NUnit example), §13 (sequencing), §14 (Q4: NUnit 4.x now). |
| 3 | `src/Shouldly.Web/**` | The template package and the failure-boundary style (`ShouldlyWebFailure` now delegates to the shared `HttpAssertionFailure`). |
| 4 | `src/Assertions.Web.Shared/**` | Shared helpers: `TryReadModel`, `ReadContentAsString`, `GetHeaders`/`GetHeaderValues`, `WildcardMatch` (via Shouldly.Web precedent), `ExecuteInDefaultSynchronizationContext`, `Guard`, `HttpAssertionFailure`. |
| 5 | `src/FluentAssertions.Web/HttpStatusCodeAssertions.cs`, `HeadersAssertions.cs`, `BadRequestAssertions.cs`, `LocationAssertions.cs` | The full assertion set to mirror (statuses, header semantics, validation errors, Location). |
| 6 | NUnit docs, "Custom Constraints" article (`docs.nunit.org/articles/nunit/extending-nunit/Custom-Constraints.html`) | The sanctioned hook pattern, including its C# 14 `extension(Is)` / `extension(ConstraintExpression)` example. |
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
| Package ID | `Assertions.Web.NUnit`, version `1.0.0` (proposed; ask if a `-preview.1` is preferred) | D1 |
| Framework floor | **NUnit 4.x now.** NUnit 5 (GA 2026-09-27) is not yet widely adopted; re-check at implementation time, and if 5.x is mainstream by then, target 5.x **only** and skip 4.x. The `NUNIT5` link-compilation machinery is reserved but **not built now**. | D8, Q4 |
| API shape | **Custom constraints for the declarative assertions** (`Assert.That(response, Is.Http200Ok)`); **one flat `Satisfies` extension** for the imperative escape hatch (no condition-list overload — `Assert.Multiple` is the idiomatic aggregation). | D2, D5, D11 |
| Naming | Constraint stems `Is.Http<Status>`, `Is.HttpHeader(...).Matching(...)`, `Is.HttpBodyEquivalentTo(...)`, `Is.HttpContentMatching(...)`, `Is.HttpBodyEmpty`; escape hatch `Satisfies`/`Satisfies<T>` (flat, inflected per §3 table of the design doc) | D3 |
| C# 14 hooks | `extension(Is)` static members + `extension(ConstraintExpression)` instance members, **with classic fallbacks** (see gap 2) | D4 |
| Exception | None of our own — failures surface as NUnit's `AssertionException` via `Assert.That`; the dump is appended from a `ConstraintResult.WriteMessageTo` override that routes through the shared `HttpAssertionFailure` (suppression-aware) | D6, P3 |
| Equivalency | `Is.HttpBodyEquivalentTo(expected)` deserializes via `TryReadModel` into `expected.GetType()` and delegates the comparison to NUnit's `Is.EqualTo(expected)` | D10 |
| Enrichment | Every failure ends with the full conversation dump via `response.Format(AssertionsWebConfig.ResponseFormatterOptions)`; nested dumps suppressed by the shared `AsyncLocal` depth | D6, P2 |
| Re-readability | Every body-reading constraint deserializes through `TryReadModel`/`ReadAsAsync` (the stream-reset invariant, design doc §4). Never read `Content` directly. | design §4 |
| Scope | Milestone 1 = statuses + headers + body equivalence + raw content + `Satisfies`. Milestone 2 = negations and the validation/Location surface (proposals in §6). `givenModelStructure` is **not** shipped. | D9 |

NUnit surface (Milestone 1):

| Stem | NUnit form |
|---|---|
| status 200 | `Assert.That(response, Is.Http200Ok)` |
| status ranges | `Is.Http1XXInformational`, `Is.Http2XXSuccessful`, `Is.Http3XXRedirection`, `Is.Http4XXClientError`, `Is.Http5XXServerError` |
| exact status | `Is.HttpStatusCode(HttpStatusCode expected)` |
| every specific status | `Is.Http100Continue` … `Is.Http308PermanentRedirect` (mirror the set in `src/FluentAssertions.Web/HttpStatusCodeAssertions.cs`) |
| header + pattern | `Is.HttpHeader(name).Matching(wildcard)` |
| whole-body equivalence | `Is.HttpBodyEquivalentTo(expected)` |
| raw body text | `Is.HttpContentMatching(wildcard)` |
| empty body | `Is.HttpBodyEmpty` |
| escape hatch | `response.Satisfies<T>(model => …)`, `response.Satisfies(response => …)`, `Func<…, Task>` async overloads — flat extensions, no condition list |

## 4. Work plan (phases)

### Phase 0 — Baseline

| Task | Done when |
|---|---|
| `dotnet build FluentAssertions.Web.slnx -c Release` and `dotnet test` from the repo root | Green baseline recorded; confirm `src/Assertions.Web.Shared/HttpAssertionFailure.cs` exists (xUnit plan Phase 1). |

### Phase 1 — The package

| Task | Files | Details |
|---|---|---|
| csproj | `src/Assertions.Web.NUnit/Assertions.Web.NUnit.csproj` (new) | Template = `src/Shouldly.Web/Shouldly.Web.csproj`: `<Version>1.0.0</Version>`, `PackageReference Include="NUnit"` (central pin `[4.0.0,5.0.0)` — the FA-style range), `PackageReference Include="System.Text.Json"`, `ProjectReference Assertions.Web` `PrivateAssets="all"`, `ProjectReference HttpMessageFormatter`, `Import Assertions.Web.Shared.props`, the `CopyProjectReferencesToPackage` target, `Readme.md` packed. `PackageTags` include `nunit;httpresponsemessage;assertionsweb;unit;unittest;integration;integrationtest;functionaltest`. |
| Assembly info | `src/Assertions.Web.NUnit/Properties/AssemblyInfo.cs` (new) | `[assembly: InternalsVisibleTo("Assertions.Web.NUnit.Tests")]` |
| Usings | `src/Assertions.Web.NUnit/GlobalUsings.cs` (new) | `System`, `System.IO`, `System.Net`, `System.Net.Http`, `System.Text`, `System.Threading.Tasks`, `Assertions.Web`, `NUnit.Framework`, `NUnit.Framework.Constraints` |
| Status constraint | `src/Assertions.Web.NUnit/Constraints/HttpStatusCodeConstraint.cs` (new) | `public sealed class HttpStatusCodeConstraint : Constraint`. Internally mirror Shouldly.Web's `StatusCodeExpectation` (range/family logic; do not promote it to shared). `public override string Description` (getter-only override — portable to NUnit 5, where `Description` is abstract; in NUnit 4 it is virtual). `public override ConstraintResult ApplyTo<TActual>(TActual actual)` → `HttpConstraintResult` (below). Null actual → failing result, message `Expected a response to assert, but found <null>.` (no dump). Do **not** override `ApplyTo(ref TActual)` (removed in NUnit 5). |
| Constraint result | `src/Assertions.Web.NUnit/Constraints/HttpConstraintResult.cs` (new) | `public class HttpConstraintResult : ConstraintResult` — constructor takes `(Constraint, object? actualValue, bool isSuccess, string? failureMessage)`. `public override void WriteActualValueTo(MessageWriter writer)` → writes a compact value (status code, or the model summary), **never** the raw `HttpResponseMessage` dump. `public override void WriteMessageTo(MessageWriter writer)` → writes the constraint's own message, then, on failure, appends `HttpAssertionFailure.AppendDump(response)` (suppression-aware; skips when `actualValue` is not an `HttpResponseMessage`). |
| C# 14 hooks | `src/Assertions.Web.NUnit/HttpIsExtensions.cs` (new) | One static class with `extension(Is)` blocks declaring static constraint factories (`Http200Ok`, `HttpStatusCode`, `HttpHeader`, `HttpBodyEquivalentTo`, `HttpBodyEmpty`, …) and `extension(ConstraintExpression expression)` blocks declaring instance factories that `expression.Append(...)` and return the constraint (so `Is.Not.Http200Ok` and `.And.HttpHeader(...)` work). All members XML-documented (CS1591). |
| Classic fallbacks | `src/Assertions.Web.NUnit/HttpConstraints.cs` (new) | A plain static class with the same members as ordinary static properties/methods (`HttpConstraints.Http200Ok`, …) for consumers on pre-C#-14 compilers, plus `new HttpStatusCodeConstraint(...)` direct construction. Document in the README (gap 2). |
| Header constraint | `src/Assertions.Web.NUnit/Constraints/HttpHeaderConstraint.cs` (new) | Presence check via shared `GetHeaders` (case-insensitive names). Instance modifier `public HttpHeaderConstraint Matching(string wildcard)` (sets the pattern; re-usable, returns `this`) and `public override ConstraintResult ApplyTo<TActual>(TActual actual)` honouring it. Description noun-phrase for clean negation, e.g. `the HTTP header "X-Correlation-ID" matching "*-*"` → `Is.Not.…` reads "not the HTTP header …". Wildcard via the shared `WildcardMatch` (anchored, case-sensitive). |
| Body constraints | `src/Assertions.Web.NUnit/Constraints/HttpBodyEquivalentToConstraint.cs`, `HttpBodyEmptyConstraint.cs`, `HttpContentMatchingConstraint.cs` (new) | `HttpBodyEquivalentToConstraint(expected)` calls `base(expected)` (so `Arguments` carries the expected). `ApplyTo`: deserialize via `TryReadModel(expected.GetType())`; on failure return the family deserialization message; on success run `Is.EqualTo(expected).ApplyTo(model)`, render that result's message with `TextMessageWriter` into a string (public API; do **not** nest `Assert.That` inside `ApplyTo` — it misbehaves under `Assert.Multiple`), and surface it under the family wording (`Expected response to have a content equivalent to a model, but it has differences:`) + dump. `HttpBodyEmptyConstraint` and `HttpContentMatchingConstraint` use `ReadContentAsString`. |
| Satisfies | `src/Assertions.Web.NUnit/SatisfyNUnitExtensions.cs` (new) | Flat `void` extensions in the **`NUnit.Framework` namespace** (precedent: Shouldly.Web extends `Shouldly`, FA extends `FluentAssertions`; visible with the existing `using NUnit.Framework;`). Overloads: `Satisfies(HttpResponseMessage, Action<HttpResponseMessage>)`, `Satisfies<TModel>(HttpResponseMessage, Action<TModel>)`, plus `Func<…, Task>` async shapes — bridged via `ExecuteInDefaultSynchronizationContext`. Implementation mirrors Shouldly.Web's `SatisfyShouldlyExtensions` against the shared `HttpAssertionFailure.Rethrow`, throwing `AssertionException` (no condition-list overload — D11). |
| Internal helpers | `src/Assertions.Web.NUnit/Internal/ResponseGuard.cs` (new) | Null response → `AssertionException` "…found <null>." (mirror Shouldly.Web's `ResponseGuard`). `[DebuggerStepThrough]` on internal helpers (no `StackTraceHidden` on netstandard2.0). |
| Package README | `src/Assertions.Web.NUnit/Readme.md` (new) | See Phase 4 (D12). |

### Phase 2 — Specs and end-to-end

| Task | Files | Details |
|---|---|---|
| Central pins | `Directory.Packages.props` | Add `NUnit` `[4.0.0,5.0.0)` and `NUnit3TestAdapter` (verify latest at implementation time; ~6.3.x as of this writing). Reuse `Microsoft.NET.Test.Sdk` 18.12.0. |
| Spec project | `test/Assertions.Web.NUnit.Tests/` (new) | Runs under NUnit 4.x; TFMs from `test/Directory.Build.props` (`net10.0;net11.0`). Spec files per area (`HttpStatusCodeConstraintSpecs`, `HttpHeaderConstraintSpecs`, `HttpBodyEquivalentToConstraintSpecs`, `HttpContentConstraintSpecs`, `SatisfyNUnitExtensionsSpecs`), `When_<situation>_it_should_<expectation>` names, `using var subject = new HttpResponseMessage { … }` construction. Four cases per assertion adapted: success (`Assert.That(act, Throws.Nothing)`); failure message contains the key fragments **and** the conversation dump (`Assert.That(act, Throws.TypeOf<AssertionException>().With.Message.Contain(...))`); argument guards (`Throws.TypeOf<ArgumentNullException>()`); null subject. Meta-assertions use NUnit itself. |
| Specific specs | `test/Assertions.Web.NUnit.Tests/` | Must include: the double-read spec (one response asserted twice — design doc §4 invariant); an `Is.Not.Http200Ok` and `.And.` composition spec (ConstraintExpression path); a classic-fallback spec (`Assert.That(response, HttpConstraints.Http200Ok)` and `new HttpStatusCodeConstraint(...)` compile and work — pins the pre-C#-14 path); an `Assert.Multiple` spec that pins and documents how a `Satisfies` failure inside the block behaves (gap 4); an async-`Satisfies` spec (bridge, no deadlock). |
| E2E project | `test/Sample.Api.NUnit.Tests/` (new) | Mirror `test/Sample.Api.FluentAssertions.Tests/` (fixture `IClassFixture<WebApplicationFactory<Program>>`, same Arrange/Act), asserting with the new surface: `Is.Http201Created`, `Is.HttpHeader("Location").Matching(...)`, `Is.HttpBodyEquivalentTo(...)`, plus a `Satisfies` block — feeds the README example. |
| Solution membership | `FluentAssertions.Web.slnx` | Add both projects. |

### Phase 3 — Release topology

| Task | Files | Details |
|---|---|---|
| Release manifest | `eng/ReleasePackages.props` | New `ReleasePackage`: `ProjectPath="src/Assertions.Web.NUnit/Assertions.Web.NUnit.csproj"`, `WatchDirectories="src/Assertions.Web.NUnit;src/Assertions.Web;src/Assertions.Web.Shared"`, `WatchFiles="Directory.Packages.props;src/Directory.Build.props"`, `DependsOn="HttpMessageFormatter"` (mirror Shouldly.Web). |
| CI | `appveyor.yml` | Add the new packable project to `artifacts` **and** `deploy`. |
| Doc validation | `build/Test-PackageDocumentation.ps1` | Must pass for the new package. |

### Phase 4 — Documentation (D12)

| Task | Files | Details |
|---|---|---|
| Package README | `src/Assertions.Web.NUnit/Readme.md` | D12 checklist: install command; `using NUnit.Framework;` + `using Assertions.Web.NUnit;`; the Milestone 1 constraint table; the **C# 14 requirement for the `Is.Http*` syntax and the classic fallbacks** (`HttpConstraints.Http*`, `new HttpStatusCodeConstraint(...)`) — state the compiler floor explicitly; a complete copy-pasteable fixture (Arrange/Act/Assert); a real `dotnet test` failure output showing the dump; `Assert.Multiple` guidance and the pinned `Satisfies`-inside-`Assert.Multiple` behavior; `Satisfies` semantics (escape hatch, deserialization, dump guarantee); `AssertionsWebConfig` configuration; a flavour-specific AI prompt block. |
| Root docs | `readme.md`, `docs/Assertions.Web/Readme.md` | Add the NUnit row to the package table + quick start + an end-to-end NUnit example; extend the "Prompt for AI agents and rapid test authoring" section with an NUnit rule block (constraints for predicates, `Satisfies` for imperative code, `Assert.Multiple` for aggregation, one flavour per project). |

## 5. Proposed failure-message layout (use verbatim unless a maintainer overrides)

NUnit renders `Expected: <Description>` / `But was: <WriteActualValueTo>`, followed by our `WriteMessageTo` content. Templates:

| Case | Description (`Expected:` line) | Extra message content |
|---|---|---|
| Status | `HTTP response with status code HttpStatusCode.OK {value: 200}` | on failure: `Expected response to be HttpStatusCode.OK {value: 200}, but found HttpStatusCode.Created {value: 201}.` |
| Null subject | — | `Expected a response to assert, but found <null>.` (no dump) |
| Header presence | `the HTTP header "X-Correlation-ID"` | on failure: `Expected response to contain the HTTP header "X-Correlation-ID", but no such header was found in the actual response.` |
| Header pattern | `the HTTP header "X-Correlation-ID" matching "*-*"` | on failure: `Expected response to contain the HTTP header "X-Correlation-ID" having a value matching "*-*", but there was no match.` |
| Body equivalence | `a content equivalent to a model of type {T}` | deserialization failure: `Expected response to have a content equivalent to a model of type {T}, but the JSON representation could not be parsed, as the operation failed with the following message: {serializer message}.`; differences: `Expected response to have a content equivalent to a model, but it has differences:` + the nested `Is.EqualTo` message |
| Raw content | `content matching "*\"author\"*"` | on failure: `Expected response to match the wildcard pattern {p} in its content, but …` |
| Empty body | `an empty content` | on failure: `Expected response to have no content.` |
| Satisfies (flat) | — (plain `AssertionException`) | `Expected response to satisfy one or more model assertions, but it wasn't:` + the inner failure text; unexpected exceptions: `Expected to successfully verify an assertion, but the following exception occurred: {ex}` |

Every failing constraint appends the conversation dump after its message content via `HttpAssertionFailure.AppendDump` (suppression-aware, `AsyncLocal`).

## 6. Gaps covered by this plan

| # | Gap | Resolution in this plan |
|---|---|---|
| 1 | **NUnit 4 vs 5 (Q4)** | Implement against the NUnit 4.x **intersection API** so the later port is mechanical: override only `ApplyTo<TActual>`; declare `Description` as a getter-only override (compiles on NUnit 4, satisfies NUnit 5's abstract member); never use `ApplyTo(ref TActual)` or the `ActualValueDelegate` overloads (removed in NUnit 5). No `NUNIT5` project yet — the adoption re-check (Q4) gates it. |
| 2 | **C# 14 consumer floor for `Is.Http*`** | The `extension(Is)`/`extension(ConstraintExpression)` hooks require a C# 14 consumer compiler (NuGet cannot express this). Ship classic fallbacks in the same package: `HttpConstraints.Http*` static properties and direct `new HttpStatusCodeConstraint(...)` construction, documented in the README. The package itself builds fine targeting `netstandard2.0` with the repo's `LangVersion=latest` (SDK 10+). |
| 3 | **Message layout** | Proposed verbatim in §5; `WriteActualValueTo` prints a compact value (never the raw response), `WriteMessageTo` prints the message then the dump. |
| 4 | **`Assert.Multiple` interplay** | Specs pin the behavior of a `Satisfies` failure inside `Assert.Multiple` (thrown `AssertionException` may be intercepted or propagate). Do not fight it; document the pinned behavior in the README and the AI prompt. Constraints themselves are `Assert.Multiple`-safe by construction (`ApplyTo` never throws; `WriteMessageTo` supplies the dump to each recorded failure). |
| 5 | **Body-equivalence message reuse** | Render the nested `Is.EqualTo(expected).ApplyTo(model)` result via `TextMessageWriter` into a string; wrap under the family wording + dump. Never call `Assert.That` inside `ApplyTo` (breaks `Assert.Multiple` accumulation and duplicate dumps). |
| 6 | **Parity naming for M2 (not in the design doc)** | Proposals to confirm on review — negations come free via `Is.Not.`; header value modifiers: `.WithValue(v)`, `.WithValues(values)`, `.Empty`, `.NotEmpty` on `HttpHeaderConstraint`; validation: `Is.HttpError(field, wildcardMessage)`, `Is.HttpOnlyError(field, wildcardMessage)`, `Is.HttpErrorMessage(wildcard)`; Location: `Is.HttpLocationMatching(wildcard)`, `Is.HttpLocation`. Constraint descriptions must negate cleanly ("the HTTP header …" not "an HTTP response with header …" where negation reads oddly). |
| 7 | **Naming collisions inside NUnit's `Is`** | Verified free: NUnit has no `Http*` members on `Is`; `Is.EquivalentTo` exists (collections) but `HttpBodyEquivalentTo` does not collide; `Matching` is an instance modifier on our constraint, not an extension on `ConstraintExpression`, so it cannot collide with NUnit's `Match`/`Matches`. |
| 8 | **Extensions namespace** | The flat `Satisfies` extensions live in the `NUnit.Framework` namespace (framework-namespace precedent, zero extra `using`); constraint types, factories and the C# 14 hooks live in `Assertions.Web.NUnit`. |
| 9 | **Non-seekable content streams** | Known quirk, not this plan's job (design doc §4): `ReadAsAsync` seeks unconditionally; a non-seekable custom stream surfaces as a "JSON could not be parsed" failure. Do not "fix" it here. |

## 7. Done criteria

- [ ] `dotnet build FluentAssertions.Web.slnx -c Release` warning-clean.
- [ ] `dotnet test` from the repo root green for **all** projects × `net10.0;net11.0`, including the new spec and e2e projects.
- [ ] C# 14 hook syntax (`Is.Http200Ok`, `.And.HttpHeader(...).Matching(...)`, `Is.Not.Http200Ok`) and the classic fallbacks both covered by specs.
- [ ] Every public member has XML docs; argument guards and the four-case spec pattern present.
- [ ] A deliberately-failing spec shows the full request/response dump in the message (assert on dump fragments); the `Assert.Multiple` behavior is pinned and documented.
- [ ] The double-read spec passes (design doc §4 invariant).
- [ ] `build/Test-PackageDocumentation.ps1` passes for the new package.
- [ ] `dotnet pack` produces the nupkg with the bundled `Assertions.Web.dll` (same structure as Shouldly.Web's package).
- [ ] `eng/ReleasePackages.props`, `appveyor.yml`, `FluentAssertions.Web.slnx`, `Directory.Packages.props` updated.
- [ ] Package README + root readme updates per D12; AI-prompt block added; the C# 14 compiler requirement stated.
- [ ] Design doc amended if any M2 decision landed here (gap 6) or if the NUnit 4 netstandard2.0 asset verification (gap 1) changed D8.
