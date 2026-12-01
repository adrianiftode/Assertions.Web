# Design: Native HTTP assertions for xUnit, NUnit and MSTest

- **Status:** Proposed — design record only. Nothing is implemented, no files outside this document are modified.
- **Date:** 2026-12-01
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

`Assertions.Web.Xunit`, `Assertions.Web.NUnit`, `Assertions.Web.MSTest`, following the Shouldly.Web packaging template: each packs its own copy of the `Assertions.Web` contract (`PrivateAssets="all"` + `CopyProjectReferencesToPackage`), references `HttpMessageFormatter` as a real dependency, includes `Assertions.Web.Shared` as source, carries a `Readme.md`, and gets an `eng/ReleasePackages.props` entry plus appveyor artifact/deploy entries.

*Rationale:* this is the established per-flavour pattern; the shared contract is additive-only and version-bumped, and each package versions independently.

### D2 — Per-framework API surface

| Framework | Surface | Exception |
|---|---|---|
| xUnit | Flat, `void`, subject-first extension methods on `HttpResponseMessage` | `XunitException` (v3: implements `IAssertionException`) |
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
| whole-body equivalence | `Should().BeAs(expected)` | `ShouldBeAs(expected)` | `IsEquivalentTo(expected)` | `Assert.That.IsEquivalentTo(response, expected)` | `Is.HttpBodyEquivalentTo(expected)` |
| escape hatch | `Should().Satisfy<T>(cb)` | `ShouldSatisfy<T>(cb)` | `Satisfies<T>(cb)` | `Assert.That.Satisfies<T>(response, cb)` | `Is.HttpBodySatisfying<T>(cb)` |

**Rejected names, with reasons:**

- `Be200Ok` on the response — an FA verb orphaned from its `Should()`; reads as an imperative addressed to the response ("response, be 200 OK"). It is the mechanical 1:1 translation this design explicitly avoids, and it cannot translate to NUnit's constraint grammar (`Is.Http200Ok` is the only natural form there).
- `ShouldBe200Ok` on the response — reads fine and matches xUnit's own `AssertExtensions` sample (`ShouldBeTrue()`), but **collides verbatim with Shouldly.Web** on the same receiver type. xUnit + Shouldly in one project is a common pairing; the two packages would become mutually exclusive by extension ambiguity. Also, it is Shouldly's brand.
- `HttpAssert.Be200Ok(response)` — a second assertion vocabulary next to `Assert`; undiscoverable; xUnit culture does not look for it.
- `Satisfy` in the declarative grammars — the base form is grammatical only after the modal "should". "response satisfy …" repeats the orphan-imperative mistake.

**Known cost of `Is`/`Satisfies`:** they read like bool queries, and `HttpResponseMessage` already has a bool sibling (`IsSuccessStatusCode`). A developer might write `Assert.True(response.Is200Ok)` and silently lose the dump. Mitigations: `void` return is visible at the call site; the condition-list and async overloads make the assertion nature obvious; the package docs carry an explicit "throws; do not use inside `Assert.True`" note.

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
- No static extension members on `Assert` (xUnit/MSTest) as a primary surface: consumers require a C# 14 compiler NuGet cannot express, F#/VB see nothing, and analyzers do not recognize them. (`Assert.Be200Ok(response)` remains a possible *secondary* opt-in surface later.)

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
| `Assertions.Web.Xunit` | reference `xunit.v3.assert` (works transitively in v2 projects; v2 has no failure-cause concept to degrade) | `netstandard2.0` |
| `Assertions.Web.NUnit` | NUnit 4; a `.v5` variant later, link-compiled with a `NUNIT5` symbol (the `FAV8`/`AAV` machinery reused) | NUnit 4 asset if available; the v5 variant must multi-target `net462;net8.0;net10.0` — NUnit 5 dropped `netstandard2.0` |
| `Assertions.Web.MSTest` | `MSTest.TestFramework` ≥ 4.0 (v3 is not binary compatible) | `netstandard2.0` (TestFramework 4.x still ships it) |

*Consequence:* the repo-wide "netstandard2.0 for every src project" convention breaks for the NUnit v5 variant only; that exception must be an explicit, documented convention change.

### D9 — Do not inherit legacy warts

The `givenModelStructure` inference-aid parameter (values ignored, kept for anonymous-type inference and backward compatibility) is **not** copied into the native packages. Fresh APIs get plain generic overloads only.

### D10 — Whole-body equivalence delegates to the native engine

`IsEquivalentTo` / `Is.HttpBodyEquivalentTo` / `Assert.That.IsEquivalentTo` deserialize into the expected type (preserving the "unmapped JSON properties are not compared" contract) and then delegate to the host engine: xUnit `Assert.Equivalent`, NUnit `Is.EqualTo`, MSTest `Assert.AreEquivalent`. Semantics diverge per framework (ordering, member inclusion); that divergence is documented per package, consistent with the existing "framework defaults and configuration affect the result" contract.

### D11 — Multi-condition `Satisfies`

The condition-list overload (`Action<T>[]`, reporting every failure) mirrors Shouldly.Web and exists for xUnit and MSTest, which have no built-in soft assertions. NUnit does not get it — `Assert.Multiple` at the call site is the idiomatic aggregation there.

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
| **E. Zero-dependency exception** — own `HttpAssertFailedException : Exception` implementing a locally declared `IAssertionException` | Viable alternative to referencing `xunit.v3.assert` (xUnit v3 matches the interface *by name*, in any namespace; v2 treats any exception as failure). D8 prefers referencing `xunit.v3.assert` and throwing `XunitException`; E remains the fallback if the dependency proves undesirable. |

### 5.2 NUnit

| Design | Verdict |
|---|---|
| **A. Pure constraints** — everything through `Is.…` | Viable for the declarative surface (and re-readable content removes the earlier blocker); rejected for `Satisfies` only, because a constraint wrapping an imperative lambda must catch/rethrow the user's inner `AssertionException`s inside `ApplyTo`, duplicating `Assert.Multiple`. |
| **B. Hybrid** — constraints + flat `Satisfies` extension | **Accepted.** |
| Versioning | NUnit 4/5 binary split mirrors the FA 6/7-vs-8 precedent; reuse the link-compilation machinery with a `NUNIT5` symbol. |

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
Assert.That.IsEquivalentTo(response, new { Author = "John", Content = "Hey, you..." });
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
| xUnit v2/v3 | `XunitException` (v3: implements `IAssertionException` → `FailureCause.Assertion`) | appended to the exception message | none built-in — `Satisfies` catches the first inner failure and rethrows with the dump |
| NUnit 4/5 | `AssertionException` via `Assert.That` | appended in a `ConstraintResult.WriteMessageTo` override | `Assert.Multiple` accumulates — dump suppression must be `AsyncLocal`, copied from `ShouldlyWebFailure` |
| MSTest 4.x | `AssertFailedException : UnitTestAssertException` | appended to the message; 4.4+ optionally `ExpectedText`/`ActualText` for structured IDE rendering | `Assert.Scope()` collects `AssertFailedException` — works only because the native type is thrown |

- **`Satisfies` exception semantics:** unexpected exceptions inside the callback are captured as assertion failures with their text (the `CollectFailuresFromAssertion` behavior), never allowed to escape as test crashes.
- **The failure boundary per framework is ~60 lines** modeled on `ShouldlyWebFailure` (`Rethrow` + `AsyncLocal` dump suppression + deserialization-failure message). Promote it into `Assertions.Web.Shared` as a framework-agnostic core parameterized by an exception factory; each native package contributes only its exception type and message layout.

---

## 8. Sharing deserialization, context capture and enrichment

Reuse unmodified:

- **`Assertions.Web` contract** (bundled, additive-only): `ISerializer`, `AssertionsWebConfig` + `AsyncLocal` scopes, `DeserializationException`. No new public types needed.
- **`Assertions.Web.Shared`** (source-shared): `ReadContentAsString`, `TryReadModel`, `GetHeaders`, `ExecuteInDefaultSynchronizationContext`, `Guard`, the `CallerArgumentExpressionAttribute` polyfill (already present for netstandard2.0).
- **`HttpMessageFormatter`**: the actual renderer; `response.Format(options)` is already assertion-framework-free.
- **The one move:** generalize `ShouldlyWebFailure` into `Assertions.Web.Shared` (§7). Release-topology consequence stated honestly: `Assertions.Web.Shared` is in every package's `WatchDirectories`, so touching it re-ships every flavour — already true today; make it a deliberate, one-time move.

---

## 9. C# 14 extension members — verdict

GA Nov 2025 (.NET 10): `extension(T receiver)` blocks; instance/static extension methods, properties, indexers, operators; identical IL to `this`-parameter methods; lower binding priority than real members; **consumers need a C# 14 compiler** (older compilers see nothing — a bare `CS1061`).

- **NUnit:** genuinely improves the integration — eliminates the `Is`-subclass dance, now the documented hook pattern. Adopt with classic fallbacks (§D4).
- **xUnit/MSTest:** the only way to get `Assert.Be200Ok(response)` from a binary package — but bought with an inexpressible consumer compiler floor, zero VB/F# support and analyzer blindness. Reject as primary.
- **Implementation:** only a marginal gain (receiver grouping). No runtime dependency; compiles onto `netstandard2.0`. The repo's `ApiAccessibilityTests` and the `#if AAV` link-compilation conventions assume classic extensions and would need a conventions update; CI needs a .NET 10+ SDK guarantee.

---

## 10. Compatibility implications for the existing target frameworks

1. **`netstandard2.0` survives for xUnit and MSTest**, breaks for NUnit 5 (see D8).
2. **Major-version splits:** NUnit 4/5 and MSTest 3/4 are binary-incompatible boundaries; floors/splits per D8. MSTest 3 users are excluded; NUnit gets the FA-style two-package treatment when needed.
3. **xUnit v2/v3 from one package:** a v3-referencing package works transitively in v2 projects; v2 has no failure-cause concept to degrade. The repo's own tests (xunit 2.9.3) exercise whichever side is chosen.
4. **Compiler level:** the repo already builds `LangVersion=latest` on modern SDKs; C# 14 syntax compiles, but any shipped extension member silently requires C# 14 at *consumer* compile time — a commitment package metadata cannot declare.
5. **Test matrix growth:** each integration needs its own test project under its own runner (specs cannot run under xUnit): `Sample.Api.*.Tests` × 2 TFMs, plus adapter/framework entries in `Directory.Packages.props` (central package management, same `VersionOverride` discipline).
6. **Release topology:** each new package needs `eng/ReleasePackages.props` (`WatchDirectories`, `DependsOn=HttpMessageFormatter`) and appveyor `artifacts`/`deploy` entries.
7. **Per-stem collision checks before shipping** — done now, expensive later: `Is200Ok`, `HasHeaderMatching`, `IsEquivalentTo`, `Satisfies` are all free on `HttpResponseMessage` (Shouldly owns `Should*`, FA owns the assertions wrapper); `Is.Http200Ok` and `Is.HttpBodyEquivalentTo` are free in NUnit's `Is`; `Assert.That.…` extensions cannot collide with built-ins. The known near-miss to document is the `IsSuccessStatusCode` bool sibling next to `Is200Ok()`.

---

## 11. Architectural trade-offs, summarized

| Decision | Recommendation | Trade-off accepted |
|---|---|---|
| Sharing model | Reuse contract + shared source + formatter; generalize `ShouldlyWebFailure` | One-time change re-ships every flavour (topology already tracks shared paths) |
| Per-framework surface | extensions (xUnit) / constraints + escape hatch (NUnit) / `Assert.That` (MSTest) | Three syntactic genres to document; collision risk only for response-level extensions |
| Naming | Constant stems, inflected verbs (`Is`/`Has`/`Matches`/`Satisfies`) | Prose brand stays "`Satisfy`" while member names inflect; bool-query tension documented |
| C# 14 extension members | NUnit hooks only | Consumer compiler floor on that surface; classic fallback shipped |
| NUnit constraints everywhere? | No — `Satisfies` stays a method | Gives up some composition on the imperative half; avoids catch/rethrow inside `ApplyTo` |
| Exceptions | Native type per framework, never custom | `Satisfies` must catch-and-rethrow native types; MSTest `Assert.Scope` and xUnit failure cause preserved |
| Version floors | xUnit v3 ref; NUnit 4 (+`.v5` via link-compile); MSTest ≥ 4.0 | NUnit split mirrors FA precedent; MSTest 3 excluded |
| TFMs | netstandard2.0 for xUnit/MSTest; NUnit v5 multi-targets | One explicit exception to the repo-wide convention |
| Legacy warts | Drop `givenModelStructure` | Asymmetric surface vs fluent packages, in exchange for a cleaner new API |
| Whole-body equivalence | Delegate to each native engine | Per-framework semantic drift, consistent with existing "framework defaults affect the result" contract |

**Overall:** if only one native integration ships first, it should be **NUnit** — the only framework whose native extension point is first-class, and whose integration ceiling (composition, `Assert.Multiple`, standard message layout) is materially higher than what extension methods can achieve for xUnit or MSTest. The cost — a 4/5 binary split — is one this repository has already demonstrated it can absorb.

---

## 12. Open questions

1. Package ID casing: `Assertions.Web.MSTest` vs `Assertions.Web.Mstest` (NuGet is case-insensitive; MSTest's official casing is "MSTest").
2. Should `Assert.Be200Ok(response)` ship later as a secondary C# 14 opt-in surface, or never?
3. Do MSTest analyzers recognize `Assert.That.…` extension methods as assertions (e.g. "test has no assertions", "assertion in catch block")? If not, document the analyzer blind spot.
4. NUnit first target: 4.x first, or 5.x first with the 4.x package following? (Decision pending ecosystem adoption of NUnit 5 as of Dec 2026.)
5. Does the multi-condition `Satisfies` overload need to cooperate with MSTest's experimental `Assert.Scope()` (double aggregation)?
6. Documentation matrix: extend the README "Package reference", "End-to-end example" and `docs/Assertions.Web/Readme.md` "Choosing between `BeAs` and `Satisfy`" with the three native columns, plus the stem table from D3.
