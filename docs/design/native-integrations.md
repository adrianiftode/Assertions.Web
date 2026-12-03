# Design: Native HTTP assertions for xUnit, NUnit and MSTest

- **Status:** Proposed — design record only. Nothing is implemented, no files outside this document are modified.
- **Date:** 2026-12-01
- **Updated:** 2026-12-01 — the six open questions resolved (§14); MSTest `Assert.Scope`/analyzer findings recorded (§8); xUnit exception strategy amended to zero-dependency (D8, §5.1); popularity data and sequencing added (§13); the xUnit coding plan added as a separate document (`native-integrations-xunit-plan.md`).
- **Scope:** three new packages extending the Assertions.Web family to the native assertion APIs of xUnit, NUnit and MSTest.

---

## 1. Purpose

The Assertions.Web family today covers FluentAssertions 6/7, FluentAssertions 8 (commercial), AwesomeAssertions and Shouldly. This document proposes adding the three big native test frameworks — xUnit, NUnit and MSTest — as new packages, and records the design decisions, the rejected alternatives and the trade-offs of that work.

The analysis focuses on the two canonical README examples:

1. `Be200Ok` — status-code assertion: `response.Should().Be200Ok();`
2. `Satisfy<TModel>` / `Satisfy` — the general-purpose escape hatch: `response.Should().Satisfy<IEnumerable<Comment>>(comments => …)`

### What those two examples do today (the mechanics every design must reproduce)

| Stage | `Be200Ok` | `Satisfy<TModel>` |
|---|---|---|
| Null guard | `ForCondition(Subject is not null)` | same |
| Deserialization | none | `TryReadModel` → `AssertionsWebConfig.Serializer`, bridged sync-over-async |
| Core check | status-code comparison | run the user lambda |
| Failure capture | `FailWith(...)` | `CollectFailuresFromAssertion` — catches **any** exception from the lambda and turns it into message text |
| Enrichment | `Subject` passed as the last `FailWith` argument → the registered `HttpResponseMessageFormatter` expands it into the full request/response dump | same, via `AssertionsFailuresFormatter` |

The four seams the library already separates are:

- **Deserialization** — `TryReadModel`, `ISerializer`, `AssertionsWebConfig` with `AsyncLocal` scopes.
- **HTTP context capture** — `ReadContentAsString`, `response.Format(options)` in `HttpMessageFormatter`.
- **Failure enrichment** — the dump appended exactly once; nested dumps suppressed (`ShouldlyWebFailure.Rethrow` + `AsyncLocal<int> SuppressDepth`).
- **Failure boundary** — the framework-native exception type and message layout.

The first three are framework-agnostic; the fourth is the only genuinely new code per framework. **Each native integration is ~90% shared infrastructure plus one small "failure boundary" file**; Shouldly.Web is the template for that file.

---

## 2. Principles

These principles are the review's conclusions and drive every decision below.

- **P1 — One vocabulary, inflected per host grammar.** The assertion *stems* are constant across every flavour; only the inflection (verb form, prefix, constraint shape) follows the host framework's grammar. 1:1 API parity between flavours is explicitly *not* a goal.
- **P2 — Thin failure boundary over shared infrastructure.** No new serialization, content-reading, formatting or configuration code. New packages reuse `Assertions.Web`, `Assertions.Web.Shared` and `HttpMessageFormatter` unmodified.
- **P3 — Native exceptions only.** Each integration throws exactly the exception type its runner recognizes (and its soft-assertion machinery collects). Never a custom exception type.
- **P4 — Framework idiom wins.** Where a framework has a first-class extension point (NUnit constraints, MSTest's `Assert.That`), use it. Where it has none (xUnit), use the shape its own documentation recommends.

---

## 3. Decisions

### D1 — Ship three new packages

`Assertions.Web.Xunit`, `Assertions.Web.NUnit`, `Assertions.Web.MSTest` (MSTest's official casing — resolution Q1), following the Shouldly.Web packaging template: each packs its own copy of the `Assertions.Web` contract (`PrivateAssets="all"` + `CopyProjectReferencesToPackage`), references `HttpMessageFormatter` as a real dependency, includes `Assertions.Web.Shared` as source, carries a `Readme.md`, and gets an `eng/ReleasePackages.props` entry plus appveyor artifact/deploy entries.

*Rationale:* this is the established per-flavour pattern; the shared contract is additive-only and version-bumped, and each package versions independently.

### D2 — Per-framework API surface

| Framework | Surface | Exception |
|---|---|---|
| xUnit | Flat, `void`, subject-first extension methods on `HttpResponseMessage` | own `HttpAssertFailedException : Exception` implementing a self-declared `IAssertionException` marker (name-matched by xUnit v3); **zero xunit dependency** (see D8) |
| NUnit | Custom constraints for the declarative assertions + one flat `Satisfies` extension for the escape hatch | `AssertionException` (raised by `Assert.That`) |
| MSTest | Extension methods on the `Assert` instance, invoked through the `Assert.That` singleton | `AssertFailedException` |

*Rationale and rejected alternatives:* see §5.

### D3 — Naming: constant stems, host-grammar inflection

The stem set is `Is<Status>`, `Has<…>`, `Matches<…>`, `IsEquivalentTo`, `Satisfies`. The verb is inflected to the host grammar:

- **Modal grammar** (FA/AAV `Should()`, Shouldly `ShouldX`): base form — `Satisfy`, `ShouldSatisfy`, `Be200Ok`.
- **Subject-first declarative grammar** (xUnit extensions): third person — `Is200Ok()`, `Satisfies<T>(…)`.
- **Verb-first `Assert.That.` grammar** (MSTest): the prefix asserts; the stem keeps the third person — `Assert.That.Is200Ok(response)`, `Assert.That.Satisfies<T>(response, …)`.
- **Constraint grammar** (NUnit): constraints are noun phrases; the participle fits — `Is.Http200Ok`, `Is.HttpBodySatisfying<T>(…)`.

The full adaptation table:

| Stem | FA / AwesomeAssertions | Shouldly.Web | xUnit | MSTest | NUnit |
|---|---|---|---|---|---|
| status 200 | `Should().Be200Ok()` | `ShouldBe200Ok()` | `Is200Ok()` | `Assert.That.Is200Ok(response)` | `Is.Http200Ok` |
| header pattern | `Should().HaveHeader(x).And.Match(p)` | `ShouldHaveHeaderMatching(x, p)` | `HasHeaderMatching(x, p)` | `Assert.That.HasHeaderMatching(response, x, p)` | `Is.HttpHeader(x).Matching(p)` |
| whole-body equivalence | `Should().BeAs(expected)` | `ShouldBeAs(expected)` | `IsEquivalentTo(expected)` | `Assert.That.IsEquivalentTo(expected, response)` | `Is.HttpBodyEquivalentTo(expected)` |
| escape hatch | `Should().Satisfy<T>(cb)` | `ShouldSatisfy<T>(cb)` | `Satisfies<T>(cb)` | `Assert.That.Satisfies<T>(response, cb)` | `Is.HttpBodySatisfying<T>(cb)` |

**Rejected names, with reasons:**

- `Be200Ok` on the response — an FA verb orphaned from its `Should()`; reads as an imperative addressed to the response ("response, be 200 OK"). It is the mechanical 1:1 translation this design explicitly avoids, and it cannot translate to NUnit's constraint grammar (`Is.Http200Ok` is the only natural form there).
- `ShouldBe200Ok` on the response — reads fine and matches xUnit's own `AssertExtensions` sample (`ShouldBeTrue()`), but **collides verbatim with Shouldly.Web** on the same receiver type. xUnit + Shouldly in one project is a common pairing; the two packages would become mutually exclusive by extension ambiguity. Also, it is Shouldly's brand.
- `HttpAssert.Be200Ok(response)` — a second assertion vocabulary next to `Assert`; undiscoverable; xUnit culture does not look for it.
- `Satisfy` in the declarative grammars — the base form is grammatical only after the modal "should". "response satisfy …" repeats the orphan-imperative mistake.

**Known cost of `Is`/`Satisfies`:** they read like bool queries, and `HttpResponseMessage` already has a bool sibling (`IsSuccessStatusCode`). A developer might write `Assert.True(response.Is200Ok)` and silently lose the dump. Mitigations: `void` return is visible at the call site; the condition-list and async overloads make the assertion nature obvious; the package docs carry an explicit "throws; do not use inside `Assert.True`" note.

**MSTest argument order:** where a natural expected/actual pair exists, MSTest follows its own expected-first convention (`Assert.AreEqual(expected, actual)`): `Assert.That.IsEquivalentTo(expected, response)`. Single-subject assertions keep the response as their only natural argument. Rationale: MSTest muscle memory, and future-proofing against argument-order analyzer rules learning custom extensions (see §8.2).

**Documentation decision:** the prose concept keeps the name "`Satisfy`" (as in the README's "Choosing between `BeAs<T>()` and `Satisfy<T>()`"); only the member name is inflected. The flavour matrix documents both.

### D4 — C# 14 extension members: NUnit hooks only

Use extension blocks **only** for the NUnit `Is` / `ConstraintExpression` hooks:

```csharp
public static class HttpConstraints
{
    extension(Is)
    {
        public static Http200OkConstraint Http200Ok => new();
    }

    extension(ConstraintExpression expression)
    {
        public Http200OkConstraint Http200Ok => expression.Append(new Http200OkConstraint());
    }
}
```

- Classic fallbacks (`new Http200OkConstraint()` and a `this ConstraintExpression` extension) ship alongside for pre-C#-14 consumers.
- No extension *properties* for assertions anywhere: a property that throws is a hostile property; a bool property checked with `Assert.True` loses the dump.
- No static extension members on `Assert` (xUnit/MSTest) as a primary surface: consumers require a C# 14 compiler NuGet cannot express, F#/VB see nothing, and analyzers do not recognize them. (`Assert.Be200Ok(response)` is a *planned* secondary opt-in surface, added once C# 14 is widely adopted — resolution Q2. Until then the primary surface stays broadly compatible, classic extensions only, and the consumer compiler floor never rises; the goal is to ship to as many consumers as possible.)

*Assessment:* extension members are a marginal implementation win (receiver grouping for the large status-code surface) and a real but conditional API win. For NUnit they eliminate the historical `Is`-subclass dance; everywhere else they are a compatibility liability.

### D5 — NUnit constraints are genuinely better for the declarative half only

Constraints win composition (`Is.Not`, `.And`, `.Or`), `Assert.Multiple` aggregation, the standard "Expected: … But was: …" layout and true native feel. They lose the imperative half: `Satisfies` as a constraint means catching the user's inner `AssertionException`s inside `ApplyTo` and re-emitting them as a `ConstraintResult` — duplicating what `Assert.Multiple` already does better at the call site.

**Decision:** constraints for status/headers/raw content and whole-body equivalence; the `Satisfies` escape hatch stays a flat extension method on the response.

### D6 — Native exception types and diagnostics (see §8)

Throw `XunitException` (xUnit), fail via `Assert.That` → `AssertionException` (NUnit), throw `AssertFailedException` (MSTest). The dump is appended once per outermost failure with `AsyncLocal` suppression, generalizing `ShouldlyWebFailure` into the shared core. A non-native exception type would demote xUnit v3's failure cause to `Exception`, break MSTest's `Assert.Scope()` collection, and break NUnit's `Assert.Multiple` reporting.

### D7 — Async stays bridged, never exposed

Public assertions are synchronous in all three frameworks' culture. The `Func<TModel, Task>` overloads keep the existing bridge: `ExecuteInDefaultSynchronizationContext` + `NoSynchronizationContextScope`. Watch MSTest 4.3's "prefer async assertions" analyzer (`MSTEST0064`) — document if it nags.

### D8 — Version floors and target frameworks

| Package | Dependency floor | TFMs |
|---|---|---|
| `Assertions.Web.Xunit` | **no xunit dependency at all**: a self-declared `IAssertionException` marker interface makes xUnit v3 classify failures as assertions (the interface is name-matched, in any namespace), and v2 treats any thrown exception as a failure. Referencing `xunit.assert` (v2) or `xunit.v3.assert` would break the other generation: both export `Xunit.Assert`, so a test project on the other version gets an ambiguous `Assert`. | `netstandard2.0` |
| `Assertions.Web.NUnit` | NUnit 4.x initially: NUnit 5 (GA 2026-09-27) is not yet widely adopted. At implementation time, if 5.x is the mainstream, target 5.x **only** and skip 4.x — supporting both has no point (resolution Q4). The link-compilation machinery (`NUNIT5` symbol, `FAV8`/`AAV` pattern) is reserved for whichever major is chosen. | NUnit 4: `netstandard2.0` asset if available; the NUnit 5 build must multi-target `net462;net8.0;net10.0` — NUnit 5 dropped `netstandard2.0` |
| `Assertions.Web.MSTest` | `MSTest.TestFramework` ≥ **4.3.0** (v3 is not binary compatible; the 4.0.x line is deprecated legacy, and `Assert.AreEquivalent` — needed by `IsEquivalentTo` — shipped in 4.3) | `netstandard2.0` (TestFramework 4.x still ships it) |

*Consequence:* the repo-wide "netstandard2.0 for every src project" convention breaks for the NUnit v5 variant only; that exception must be an explicit, documented convention change.

### D9 — Do not inherit legacy warts

The `givenModelStructure` inference-aid parameter (values ignored, kept for anonymous-type inference and backward compatibility) is **not** copied into the native packages. Fresh APIs get plain generic overloads only.

### D10 — Whole-body equivalence delegates to the native engine

`IsEquivalentTo` / `Is.HttpBodyEquivalentTo` / `Assert.That.IsEquivalentTo` deserialize into the expected type (preserving the "unmapped JSON properties are not compared" contract) and then delegate to the host engine: NUnit `Is.EqualTo`, MSTest `Assert.AreEquivalent`. Semantics diverge per framework (ordering, member inclusion); that divergence is documented per package, consistent with the existing "framework defaults and configuration affect the result" contract.

**xUnit exception (D8 × D10):** the zero-dependency exception strategy means the xUnit package has no xUnit engine to call (`Assert.Equivalent` lives in `xunit.assert`/`xunit.v3.assert`, which would reintroduce the ambiguous-`Assert` problem). `IsEquivalentTo` is therefore deferred to Milestone 2 of the coding plan, with a decision between an in-package object-graph comparer and dropping the member from xUnit. NUnit and MSTest delegate as stated.

### D11 — Multi-condition `Satisfies`

The condition-list overload (`Action<T>[]`, reporting every failure) mirrors Shouldly.Web and exists for xUnit and MSTest, which have no built-in soft assertions. NUnit does not get it — `Assert.Multiple` at the call site is the idiomatic aggregation there. For MSTest, the condition list is the library's soft-assertion story: it must not be combined with `Assert.Scope()` (see §8.1).

### D12 — Documentation: humans first, AI-usable from package artifacts alone (resolution Q6)

Each package README must let a human *and* an AI agent write correct tests without reading repository code:

- exact package ID and install command; the `using` directives;
- the full stem table for that flavour (the D3 matrix, filtered to the flavour);
- a complete, copy-pasteable fixture with Arrange/Act/Assert;
- a real `dotnet test` failure output showing the conversation dump;
- the composition rules of the surface: flat `void` calls (xUnit), constraint chaining (NUnit), `Assert.That.` calls (MSTest);
- the `Satisfies` escape-hatch semantics and the deserialization/dump guarantees;
- `AssertionsWebConfig` configuration and the "throw `AssertFailedException`, do not use inside `Assert.True`" notes.

The root README's "Prompt for AI agents and rapid test authoring" section gains one rule block per native flavour, following its existing pattern (package choice, exact signatures from the installed XML docs, no manual deserialization, no mixing flavours, evidence-based verification with `dotnet test`).

---

## 4. Content re-readability is a library invariant (correction recorded)

During the review, the "one-shot content" trap was raised against NUnit's `Is.X.And.Y` chains: `HttpResponseMessage.Content` is consumable once, so a chained body constraint would re-deserialize a consumed stream.

**This is wrong.** The shared deserialization path deliberately resets the stream:

- `src/Assertions.Web.Shared/HttpContentExtensions.cs` — `ReadAsAsync` calls `contentStream.Seek(0, SeekOrigin.Begin)` **before** deserialization (line 33) and **after** it (line 46).
- Spec `When_asserting_response_content_with_a_certain_assertion_to_twice_satisfy_assertion_it_should_succeed` (`test/FluentAssertions.Web.Tests/SatisfyModelAssertionsSpecs.cs`) chains two deserializing `Satisfy<Model>` calls on one response across all four flavours.
- The e2e Sample.Api tests chain `BeAs` after other assertions against a real `WebApplicationFactory` host.

So an NUnit constraint chain re-reads content exactly like the fluent chain does. The residual design rule is a routing convention, not a blocker: **every body-reading constraint must deserialize through `TryReadModel`/`ReadAsAsync`**, never a direct `ReadAsStringAsync`. Note the asymmetry recorded for future work: the deserializer's `Seek(0)` is unconditional, while the formatter guards with `if (stream.CanSeek)` (`src/HttpMessageFormatter/Internal/HttpContentExtensions.cs:51`); a genuinely non-seekable custom stream surfaces as `NotSupportedException`, which `TryReadModel` already converts into a "JSON could not be parsed" failure. That diagnostic quirk exists today for FA/Shouldly; an NUnit chain just re-exposes it more often. Remaining nuance: each chained body constraint pays one deserialization pass and sees a fresh model instance — fine for declarative predicates, but no cross-constraint state sharing.

---

## 5. Alternatives considered per framework

### 5.1 xUnit

| Design | Verdict |
|---|---|
| **A. Companion static class** `HttpAssert.Be200Ok(response)` | Rejected. A second vocabulary next to `Assert`; undiscoverable; xUnit's own docs frame helpers as *wrapping* `Assert`, not paralleling it. |
| **B. Flat subject-first extensions** `response.Is200Ok()` | **Accepted.** The shape xUnit projects already accept from Shouldly/FA; `void` return (no invented `.And` chain). |
| **C. `Assert.Be200Ok` via C# 14 static extension members** | Rejected as primary (compiler floor, VB/F# invisibility, analyzer blindness). Possible secondary opt-in later. |
| **D. Source package partial `Assert`** (`xunit.v3.assert.source`) | Rejected: cannot ship as a binary NuGet package. |
| **E. Zero-dependency exception** — own `HttpAssertFailedException : Exception` implementing a self-declared `IAssertionException` | **Accepted (D8).** Referencing `xunit.assert` or `xunit.v3.assert` breaks the other generation: both export `Xunit.Assert`, so the opposite-generation test project gets an ambiguous `Assert`. xUnit v3 matches the marker interface *by name*, in any namespace; v2 treats any thrown exception as a failure. |

### 5.2 NUnit

| Design | Verdict |
|---|---|
| **A. Pure constraints** — everything through `Is.…` | Viable for the declarative surface (and re-readable content removes the earlier blocker); rejected for `Satisfies` only, because a constraint wrapping an imperative lambda must catch/rethrow the user's inner `AssertionException`s inside `ApplyTo`, duplicating `Assert.Multiple`. |
| **B. Hybrid** — constraints + flat `Satisfies` extension | **Accepted.** |
| Versioning | Start on NUnit 4.x; if 5.x is mainstream at implementation time, target 5.x only (Q4). The `NUNIT5` link-compilation machinery is reserved either way. |

### 5.3 MSTest

| Design | Verdict |
|---|---|
| **A. `Assert.That.…` hook** — extensions on the `Assert` instance | **Accepted.** Microsoft's documented custom-assertion pattern; discoverable in IntelliSense next to built-ins. Cost: `Assert.That` is both the hook property and an assertion *method* (`Assert.That(condition)`); Microsoft's own docs flag the double meaning. The subject lands after the verb (`Assert.That.Satisfies<T>(response, cb)`) — acceptable, precedent `Assert.That.IsPrime(value)`; `Assert.That.BodySatisfies<T>` is the verbose alternative if clarity wins. |
| **B. Static extension members on `Assert`** (`Assert.Be200Ok(response)`) | Rejected as primary; same reasons as xUnit Design C. |
| **C. Flat extensions on the response** | Rejected: least MSTest-ish; MSTest developers reach for `Assert.*`. |
| Exception | Must be exactly `AssertFailedException` so `Assert.Scope()` (experimental) keeps collecting it. 4.4+ `ExpectedText`/`ActualText` can carry structured status codes if the floor is raised. |

---

## 6. Recommended API examples

Shared fixture (identical Arrange/Act in every flavour, as in the README's end-to-end example):

```csharp
public class CommentsApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    public CommentsApiTests(WebApplicationFactory<Program> factory) => _factory = factory;
}
```

### 6.1 xUnit — `Assertions.Web.Xunit`

```csharp
using Xunit;
using Assertions.Web.Xunit;

response.Is200Ok();
response.Is2XXSuccessful();
response.HasHeaderMatching("X-Correlation-ID", "*-*");
response.IsEquivalentTo(new { Author = "John", Content = "Hey, you..." });
response.Satisfies<IEnumerable<Comment>>(comments =>
{
    Assert.Equal(2, comments.Count());
    Assert.All(comments, c => Assert.True(c.CommentId > 0));
});
// all-failures variant (condition list), mirroring Shouldly.Web:
response.Satisfies<IEnumerable<Comment>>(
    comments => Assert.Equal(2, comments.Count()),
    comments => Assert.All(comments, c => Assert.True(c.CommentId > 0)));
```

### 6.2 NUnit — `Assertions.Web.NUnit`

```csharp
using NUnit.Framework;
using Assertions.Web.NUnit;

Assert.That(response, Is.Http200Ok);
Assert.That(response, Is.Http200Ok.And.HttpHeader("X-Correlation-ID").Matching("*-*"));
Assert.That(response, Is.Http200Ok.And.HttpBodyEquivalentTo(new { Author = "John" }));

// the imperative escape hatch stays a method — constraints are for predicates:
response.Satisfies<IEnumerable<Comment>>(comments =>
{
    Assert.That(comments, Has.Count.EqualTo(2));
    Assert.That(comments.Select(c => c.CommentId), Is.Unique);
});

// NUnit's own aggregation, no library machinery needed:
Assert.Multiple(() =>
{
    Assert.That(response, Is.Http200Ok);
    Assert.That(response, Is.HttpHeader("X-Correlation-ID").Matching("*-*"));
});
```

### 6.3 MSTest — `Assertions.Web.MSTest`

```csharp
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assertions.Web.MSTest;

Assert.That.Is200Ok(response);
Assert.That.HasHeaderMatching(response, "X-Correlation-ID", "*-*");
Assert.That.IsEquivalentTo(new { Author = "John", Content = "Hey, you..." }, response);
Assert.That.Satisfies<IEnumerable<Comment>>(response, comments =>
{
    Assert.AreEqual(2, comments.Count());
    CollectionAssert.AllItemsAreNotNull(comments.ToList());
});

// optional C# 14 secondary surface later — same implementation, static extension members:
// Assert.Be200Ok(response);
```

---

## 7. Failure exceptions and diagnostics

| Framework | Native exception | Dump attachment | Soft-assertion interplay |
|---|---|---|---|
| xUnit v2/v3 | own `HttpAssertFailedException` implementing a self-declared `IAssertionException` (v3 name-matches it → `FailureCause.Assertion`; v2 needs no special type) | appended to the exception message | none built-in — `Satisfies` catches the first inner failure and rethrows with the dump |
| NUnit 4/5 | `AssertionException` via `Assert.That` | appended in a `ConstraintResult.WriteMessageTo` override | `Assert.Multiple` accumulates — dump suppression must be `AsyncLocal`, copied from `ShouldlyWebFailure` |
| MSTest 4.x | `AssertFailedException : UnitTestAssertException` | appended to the message; 4.4+ optionally `ExpectedText`/`ActualText` for structured IDE rendering | `Assert.Scope()` collects `AssertFailedException` — works only because the native type is thrown |

- **`Satisfies` exception semantics:** unexpected exceptions inside the callback are captured as assertion failures with their text (the `CollectFailuresFromAssertion` behavior), never allowed to escape as test crashes.
- **The failure boundary per framework is ~60 lines** modeled on `ShouldlyWebFailure` (`Rethrow` + `AsyncLocal` dump suppression + deserialization-failure message). Promote it into `Assertions.Web.Shared` as a framework-agnostic core parameterized by an exception factory; each native package contributes only its exception type and message layout.

---

## 8. MSTest: Assert.Scope interplay and analyzer cooperation (resolutions Q3, Q5)

### 8.1 Assert.Scope: verified behavior and the resulting rule

Verified against the MSTest source (`src/MSTest/TestFramework/Assertions/AssertScope.cs`, `Assert.Scope.cs`, current at the time of writing):

- `Assert.Scope()` returns `IDisposable`; the collecting type is `internal sealed AssertScope` with an `AsyncLocal<AssertScope?> CurrentScope`.
- A failure becomes soft only when the built-in assertion helpers route it into `AssertScope.Current.AddError(AssertFailedException)`. There is **no public hook** for third-party code to report a failure into the active scope.
- `Assert.Fail` and `Assert.Inconclusive` are documented to always throw, even inside a scope.

Consequences for `Assert.That.*` assertions:

1. A custom assertion that throws `AssertFailedException` is **hard even inside an `Assert.Scope()`**: it propagates immediately, aborting the scope. This matches `Assert.Fail` semantics and is acceptable, but it is an asymmetry against built-in asserts and must be stated on the package README.
2. The multi-condition `Satisfies<T>(conditions)` aggregation must **not** use `Assert.Scope()` internally — nested scopes throw `InvalidOperationException`, and the collection is invisible to third-party code anyway. Its catch-per-condition implementation is scope-independent; but inside a user scope the inner built-in asserts stop throwing, so the condition list degenerates: failures are collected by the scope *without the HTTP dump*, and the library aggregates nothing. **Rule: use either the `Satisfies` condition list or `Assert.Scope()`, never both.** The condition list — which reports every failure *with* the conversation dump — is the library's soft-assertion story for HTTP.
3. Revisit when `Assert.Scope` leaves experimental status or exposes a public failure-reporting hook; if a hook appears, route the library's failures through it so `Assert.That.*` becomes soft inside scopes and keeps the dump.

### 8.2 Analyzer cooperation (MSTEST0001–MSTEST0093)

Verified against the MSTest.Analyzers source (`AvoidAssertsInCatchBlocksAnalyzer.cs`, `Helpers/DiagnosticIds.cs`, current at the time of writing):

- There is **no "test method must contain an assertion" rule** — nothing to satisfy there.
- **MSTEST0058** (assertions in catch blocks) has two paths. The invocation path matches only methods whose *containing type* is `Assert`/`StringAssert`/`CollectionAssert` — a third-party extension invoked as `Assert.That.Is200Ok(...)` has this library's static class as containing type, so it is **not recognized today**. The throw path flags any `throw new AssertFailedException(...)` (via `DerivesFrom`), including inside our library code — **so always throwing `AssertFailedException` from the package does help the analyzers.**
- Design choices that help analyzers today and keep a clean upgrade path for tomorrow:
  - Hang every custom assertion off the `Assert.That` singleton — a single, trivially recognizable pattern (a future analyzer needs only "extension method whose receiver is the `Assert` instance") — instead of scattering extensions over arbitrary receivers.
  - Follow MSTest's **expected-first** convention where a natural expected/actual pair exists (`Assert.That.IsEquivalentTo(expected, response)`); single-subject assertions keep the response as their only natural argument. This matches `Assert.AreEqual(expected, actual)` muscle memory and future-proofs against argument-order rules (MSTEST0017) ever learning custom extensions.
  - **MSTEST0064** (prefer async assertions) targets built-in `Assert.Throws` today and does not match custom extensions. Monitor its evolution: if it starts flagging sync custom assertions in async tests, either add Task-returning overloads or document the suppression — recorded as a follow-up.
- Follow-up (not part of this change): contribute an analyzer enhancement upstream so invocation-path rules recognize `Assert.That.…` extensions; the design above is what makes that enhancement one simple receiver-type check.

---

## 9. Sharing deserialization, context capture and enrichment

Reuse unmodified:

- **`Assertions.Web` contract** (bundled, additive-only): `ISerializer`, `AssertionsWebConfig` + `AsyncLocal` scopes, `DeserializationException`. No new public types needed.
- **`Assertions.Web.Shared`** (source-shared): `ReadContentAsString`, `TryReadModel`, `GetHeaders`, `ExecuteInDefaultSynchronizationContext`, `Guard`, the `CallerArgumentExpressionAttribute` polyfill (already present for netstandard2.0).
- **`HttpMessageFormatter`**: the actual renderer; `response.Format(options)` is already assertion-framework-free.
- **The one move:** generalize `ShouldlyWebFailure` into `Assertions.Web.Shared` (§7). Release-topology consequence stated honestly: `Assertions.Web.Shared` is in every package's `WatchDirectories`, so touching it re-ships every flavour — already true today; make it a deliberate, one-time move.

---

## 10. C# 14 extension members — verdict

GA Nov 2025 (.NET 10): `extension(T receiver)` blocks; instance/static extension methods, properties, indexers, operators; identical IL to `this`-parameter methods; lower binding priority than real members; **consumers need a C# 14 compiler** (older compilers see nothing — a bare `CS1061`).

- **NUnit:** genuinely improves the integration — eliminates the `Is`-subclass dance, now the documented hook pattern. Adopt with classic fallbacks (§D4).
- **xUnit/MSTest:** the only way to get `Assert.Be200Ok(response)` from a binary package — but bought with an inexpressible consumer compiler floor, zero VB/F# support and analyzer blindness. Reject as primary.
- **Implementation:** only a marginal gain (receiver grouping). No runtime dependency; compiles onto `netstandard2.0`. The repo's `ApiAccessibilityTests` and the `#if AAV` link-compilation conventions assume classic extensions and would need a conventions update; CI needs a .NET 10+ SDK guarantee.

---

## 11. Compatibility implications for the existing target frameworks

1. **`netstandard2.0` survives for xUnit and MSTest**, breaks for NUnit 5 (see D8).
2. **Major-version splits:** NUnit 4/5 and MSTest 3/4 are binary-incompatible boundaries; floors per D8. MSTest 3 users are excluded; for NUnit, one major is chosen at implementation time by adoption (Q4) — no dual-package commitment.
3. **xUnit v2/v3 from one package:** the zero-dependency exception (D8) makes one package work in both generations without ambiguous `Xunit.Assert` references; v2 has no failure-cause concept to degrade. The repo's own tests (xunit 2.9.3) exercise the v2 side, the new spec project the v3 side.
4. **Compiler level:** the repo already builds `LangVersion=latest` on modern SDKs; C# 14 syntax compiles, but any shipped extension member silently requires C# 14 at *consumer* compile time — a commitment package metadata cannot declare.
5. **Test matrix growth:** each integration needs its own test project under its own runner (specs cannot run under xUnit): `Sample.Api.*.Tests` × 2 TFMs, plus adapter/framework entries in `Directory.Packages.props` (central package management, same `VersionOverride` discipline).
6. **Release topology:** each new package needs `eng/ReleasePackages.props` (`WatchDirectories`, `DependsOn=HttpMessageFormatter`) and appveyor `artifacts`/`deploy` entries.
7. **Per-stem collision checks before shipping** — done now, expensive later: `Is200Ok`, `HasHeaderMatching`, `IsEquivalentTo`, `Satisfies` are all free on `HttpResponseMessage` (Shouldly owns `Should*`, FA owns the assertions wrapper); `Is.Http200Ok` and `Is.HttpBodyEquivalentTo` are free in NUnit's `Is`; `Assert.That.…` extensions cannot collide with built-ins. The known near-miss to document is the `IsSuccessStatusCode` bool sibling next to `Is200Ok()`.

---

## 12. Architectural trade-offs, summarized

| Decision | Recommendation | Trade-off accepted |
|---|---|---|
| Sharing model | Reuse contract + shared source + formatter; generalize `ShouldlyWebFailure` | One-time change re-ships every flavour (topology already tracks shared paths) |
| Per-framework surface | extensions (xUnit) / constraints + escape hatch (NUnit) / `Assert.That` (MSTest) | Three syntactic genres to document; collision risk only for response-level extensions |
| Naming | Constant stems, inflected verbs (`Is`/`Has`/`Matches`/`Satisfies`) | Prose brand stays "`Satisfy`" while member names inflect; bool-query tension documented |
| C# 14 extension members | NUnit hooks only | Consumer compiler floor on that surface; classic fallback shipped |
| NUnit constraints everywhere? | No — `Satisfies` stays a method | Gives up some composition on the imperative half; avoids catch/rethrow inside `ApplyTo` |
| Exceptions | Native type per framework, never custom | `Satisfies` must catch-and-rethrow native types; MSTest `Assert.Scope` and xUnit failure cause preserved |
| Version floors | xUnit v3 ref; NUnit 4.x now, 5.x-only if mainstream at implementation time (Q4); MSTest ≥ 4.0 | One NUnit major chosen by adoption — no dual-package commitment; MSTest 3 excluded |
| TFMs | netstandard2.0 for xUnit/MSTest; NUnit v5 multi-targets | One explicit exception to the repo-wide convention |
| Legacy warts | Drop `givenModelStructure` | Asymmetric surface vs fluent packages, in exchange for a cleaner new API |
| Whole-body equivalence | Delegate to each native engine | Per-framework semantic drift, consistent with existing "framework defaults affect the result" contract |

**Sequencing:** see §13 — the decision is to implement **xUnit first**, not NUnit: the most popular framework by a wide margin, and the lowest-risk integration (no constraint base-class version risk, no experimental APIs, and, after D8's amendment, zero test-framework package dependency).

---

## 13. Popularity and sequencing (2026-12-01)

Cumulative NuGet downloads at the time of writing (NuGet gallery search API, 2026-12-01):

| Package | Total downloads | Latest stable |
|---|---|---|
| xunit | 1,174,885,970 | 2.9.3 |
| xunit.v3 | 77,823,840 | 4.0.3 |
| NUnit | 755,971,390 | 5.0.0 |
| MSTest.TestFramework | 525,713,697 | 4.5.3 |
| FluentAssertions (context) | 832,406,628 | 8.11.0 |

Decisions:

- **xUnit is the most popular flavour and ships first.** It is ~1.5× NUnit and ~2.2× MSTest.TestFramework in cumulative downloads, and it is the cheapest, most stable integration in this design: no constraint base-class version risk (NUnit 4 vs 5), no experimental APIs (MSTest `Assert.Scope`), and — after D8's zero-dependency exception — no test-framework package dependency at all.
- The installed base is still predominantly xunit 2.x (latest stable 2.9.3; v3 at ~78M downloads). This validates the single-package v2/v3 design: the v2 smoke project in the coding plan proves it.
- Sequencing: **xUnit → NUnit → MSTest.** NUnit second (its 4-vs-5 adoption question matures meanwhile; it is the largest integration). MSTest third (final design, but benefits from MSTest 4.x stabilization).
- The implementable coding plan for the xUnit package lives in a separate document: [`native-integrations-xunit-plan.md`](native-integrations-xunit-plan.md). The equivalent plan for the second flavour is [`native-integrations-nunit-plan.md`](native-integrations-nunit-plan.md); it assumes the shared failure-boundary promotion from the xUnit plan's Phase 1 is already done. The third-flavour plan is [`native-integrations-mstest-plan.md`](native-integrations-mstest-plan.md), under the same assumption.

---

## 14. Open questions — resolutions (2026-12-01)

| # | Question | Resolution |
|---|---|---|
| 1 | Package ID casing | `Assertions.Web.MSTest` — MSTest's official casing. |
| 2 | `Assert.Be200Ok` C# 14 secondary surface | Ship it later, once C# 14 is widely adopted (a "couple of years"). Until then, keep the primary surface broadly compatible — classic extensions, no consumer compiler floor — and ship to as many consumers as possible. |
| 3 | Analyzer recognition of `Assert.That.…` | Answered, see §8.2: no "must contain an assertion" rule exists; MSTEST0058's throw path already covers this library because it throws `AssertFailedException`; the design helps analyzers by keeping everything on the `Assert.That` singleton and using expected-first argument order for comparisons; an upstream analyzer enhancement is a follow-up. |
| 4 | NUnit 4-first vs 5-first | Start with NUnit 4.x; NUnit 5 (GA 2026-09-27) is not yet widely adopted. Re-check adoption at implementation time: if 5.x is mainstream by then, target 5.x only and skip 4.x — supporting both has no point. |
| 5 | `Assert.Scope()` interplay | Answered, see §8.1: custom assertions are hard inside scopes (no public hook); the `Satisfies` condition list is the soft-assertion story; never combine the two; revisit when the API leaves experimental. |
| 6 | Documentation for humans and AI | New decision D12: humans first, and AI agents must be able to author tests from package artifacts alone — per-package READMEs with the full vocabulary, copy-pasteable fixtures, failure output and flavour-specific AI-prompt blocks; the root README's "Prompt for AI agents and rapid test authoring" gains a block per native flavour. |

Remaining follow-ups (tracked, not blocking):

- NUnit adoption check at implementation time (Q4).
- `Assert.Scope` public-hook revisit when it leaves experimental (Q5).
- MSTEST0064 evolution: async custom assertions if the rule generalizes (Q3).
- Upstream MSTest analyzer enhancement for `Assert.That.…` recognition (Q3).
- Extend the root README / `docs/Assertions.Web/Readme.md` with the native flavour columns and the AI-prompt blocks (Q6 / D12).
