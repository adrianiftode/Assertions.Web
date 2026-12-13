#if AAV
namespace AwesomeAssertions.Web;
#else
namespace FluentAssertions.Web;
#endif

/// <summary>
/// Contains a number of methods to assert that an <see cref="HttpResponseMessage"/> is in the expected state related to HTTP headers.
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="HeadersAssertions"/> instance is bound to one header name, supplied when the group is created by
/// <see cref="HttpResponseMessageAssertions.HaveHeader"/>. Methods such as <see cref="Match"/>, <see cref="BeEmpty"/>, <see cref="NotBeEmpty"/>,
/// <see cref="BeValues"/> and <see cref="BeValue"/> inspect only that header and return
/// <see cref="HeadersAssertions"/> again, so they can be composed with <c>And</c>.
/// </para>
/// <para>
/// The group derives from <see cref="HttpResponseMessageAssertions"/>, so status, content and general assertions
/// remain available from <c>And</c>. A method declared here can hide a general method with the same name:
/// <see cref="BeEmpty"/> asserts that this header has no values, whereas a fresh
/// <c>response.Should().BeEmpty()</c> asserts that the response content is empty.
/// </para>
/// <para>
/// Call <see cref="HttpResponseMessageAssertions.HaveHeader"/> again (on the response or from <c>And</c>) to
/// switch to another header. <see cref="HttpResponseMessageAssertions.NotHaveHeader"/> and <see cref="HttpResponseMessageAssertions.NotHaveLocation"/> return
/// <see cref="HttpResponseMessageAssertions"/> rather than this group.
/// </para>
/// <para>
/// Header names are matched case-insensitively, as required by HTTP. Value comparison is deliberately method-specific:
/// <see cref="BeValue"/> ignores case for compatibility, while <see cref="BeValues"/> and <see cref="Match"/> compare
/// values case-sensitively. HTTP field values are not universally case-insensitive, so the library does not normalize
/// them globally.
/// </para>
/// <para>
/// This type and its <c>And</c> chaining are available in AwesomeAssertions and FluentAssertions 8 and later.
/// In earlier FluentAssertions versions the same assertions are extension methods that return the same types.
/// </para>
/// </remarks>
/// <seealso cref="LocationAssertions"/>
/// <seealso cref="HttpResponseMessageAssertions"/>
public class HeadersAssertions : HttpResponseMessageAssertions
{
    /// <summary>
    /// The HTTP header name to be asserted.
    /// </summary>
    protected readonly string Header;

#if FAV8
    /// <summary>
    /// Initialized a new instance of the <see cref="HeadersAssertions"/>
    /// class.
    /// </summary>
    /// <param name="value">The subject value to be asserted.</param>
    /// <param name="header">The HTTP header name to be asserted.</param>
    /// <param name="assertionChain">The assertion chain to build and manage assertions.</param>
    public HeadersAssertions(HttpResponseMessage value, string header, AssertionChain assertionChain) : base(value, assertionChain) => Header = header;
#else
    /// <summary>
    /// Initialized a new instance of the <see cref="HeadersAssertions"/>
    /// class.
    /// </summary>
    /// <param name="value">The subject value to be asserted.</param>
    /// <param name="header">The HTTP header name to be asserted.</param>
    public HeadersAssertions(HttpResponseMessage value, string header) : base(value) => Header = header;
#endif
    /// <summary>
    /// Asserts that an existing HTTP header in an HTTP response contains at least a value that matches a wildcard pattern.
    /// </summary>
    /// <remarks>
    /// The header name is matched case-insensitively. The wildcard pattern is an anchored, case-sensitive text
    /// pattern: casing in the pattern must match the value exactly.
    /// </remarks>
    /// <param name="expectedWildcardValue">
    /// The wildcard pattern with which the subject is matched, where * and ? have special meanings.
    /// <remarks>
    ///     <para>* - Matches any number of characters. You can use the asterisk (*) anywhere in a character string. Example: wh* finds what, white, and why, but not awhile or watch.</para>
    ///     <para>? - Matches a single alphabet in a specific position. Example: b?ll finds ball, bell, and bill.</para>
    /// </remarks>
    /// </param>
    /// <param name="because">
    /// A formatted phrase as is supported by <see cref="string.Format(string,object[])" /> explaining why the assertion
    /// is needed. If the phrase does not start with the word <i>because</i>, it is prepended automatically.
    /// </param>
    /// <param name="becauseArgs">
    /// Zero or more objects to format using the placeholders in <see paramref="because" />.
    /// </param>
    /// <returns>The same <see cref="HeadersAssertions"/> group for the header under test.</returns>
    [CustomAssertion]
    public AndConstraint<HeadersAssertions> Match(string expectedWildcardValue, string because = "", params object[] becauseArgs)
    {
        Guard.ThrowIfArgumentIsNull(expectedWildcardValue, nameof(expectedWildcardValue), "Cannot verify an HTTP header to be a value against a <null> value. Use And.BeEmpty to test if the HTTP header has no values.");

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
            .ForCondition(Subject is not null)
            .BecauseOf(because, becauseArgs)
            .FailWith("Expected a {context:response} to assert{reason}, but found <null>.");

        IEnumerable<string> headerValues = Subject!.GetHeaderValues(Header);

        var matchFound = headerValues.Any(headerValue =>
        {
            using var scope = new AssertionScope();
            headerValue.Should().Match(expectedWildcardValue);
            return !scope.Discard().Any();
        });

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
                     .BecauseOf(because, becauseArgs)
                     .ForCondition(matchFound)
                     .FailWith("Expected {context:response} to contain " +
                               "the HTTP header {0} having a value matching {1}, but there was no match{reason}. {2}",
                         Header,
                         expectedWildcardValue,
                         new HttpResponseDump(Subject!));

        return new AndConstraint<HeadersAssertions>(this);
    }

    /// <summary>
    /// Asserts that an existing HTTP header in an HTTP response has no values.
    /// </summary>
    /// <remarks>
    /// This method targets the header selected by <c>HaveHeader</c> or <c>HaveLocation</c>; it does not assert that
    /// the response content is empty. The header name is matched case-insensitively. Because this group declares
    /// <c>BeEmpty</c>, it hides the response-content <c>BeEmpty</c> inherited from
    /// <see cref="HttpResponseMessageAssertions"/>. Start a new <c>response.Should()</c> chain when the response
    /// content must be checked.
    /// </remarks>
    /// <param name="because">
    /// A formatted phrase as is supported by <see cref="string.Format(string,object[])" /> explaining why the assertion
    /// is needed. If the phrase does not start with the word <i>because</i>, it is prepended automatically.
    /// </param>
    /// <param name="becauseArgs">
    /// Zero or more objects to format using the placeholders in <see paramref="because" />.
    /// </param>
    /// <returns>The same <see cref="HeadersAssertions"/> group for the header under test.</returns>
    [CustomAssertion]
    public new AndConstraint<HeadersAssertions> BeEmpty(string because = "", params object[] becauseArgs)
    {
        var headerValues = Subject.GetHeaderValues(Header);

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(!headerValues.Any())
                    .FailWith("Expected {context:response} to contain " +
                              "the HTTP header {0} with no header values, but found the header and it has values {1} in the actual response{reason}. {2}",
                        Header,
                        headerValues,
                        new HttpResponseDump(Subject!));

        return new AndConstraint<HeadersAssertions>(this);
    }

    /// <summary>
    /// Asserts that an existing HTTP header in an HTTP response has any values.
    /// </summary>
    /// <remarks>The header name is matched case-insensitively.</remarks>
    /// <param name="because">
    /// A formatted phrase as is supported by <see cref="string.Format(string,object[])" /> explaining why the assertion
    /// is needed. If the phrase does not start with the word <i>because</i>, it is prepended automatically.
    /// </param>
    /// <param name="becauseArgs">
    /// Zero or more objects to format using the placeholders in <see paramref="because" />.
    /// </param>
    /// <returns>The same <see cref="HeadersAssertions"/> group for the header under test.</returns>
    [CustomAssertion]
    public AndConstraint<HeadersAssertions> NotBeEmpty(string because = "", params object[] becauseArgs)
    {
        var headerValues = Subject.GetHeaderValues(Header);

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
            .BecauseOf(because, becauseArgs)
            .ForCondition(headerValues.Any())
            .FailWith("Expected {context:response} to contain " +
                      "the HTTP header {0} with any header values, but found the header and it has no values in the actual response{reason}. {2}",
                Header,
                headerValues,
                new HttpResponseDump(Subject!));

        return new AndConstraint<HeadersAssertions>(this);
    }

    /// <summary>
    /// Asserts that an existing HTTP header in an HTTP response has an expected list of header values.
    /// </summary>
    /// <remarks>
    /// The header name is matched case-insensitively, as required by HTTP. The complete collection of values exposed
    /// by <see cref="System.Net.Http.Headers.HttpHeaders"/> is compared with <paramref name="expectedValues"/>,
    /// the order of the values is ignored, and the values are compared case-sensitively. The assertion does not split
    /// values on commas: if the header exposes <c>GET, POST</c> as one value, expect one <c>GET, POST</c> element;
    /// if it exposes <c>GET</c> and <c>POST</c> as two values, expect two elements. Use <see cref="BeEmpty"/> for a
    /// header with no values.
    /// </remarks>
    /// <param name="expectedValues">
    /// The expected values with which the HTTP headers values list is compared.
    /// </param>
    /// <param name="because">
    /// A formatted phrase as is supported by <see cref="string.Format(string,object[])" /> explaining why the assertion
    /// is needed. If the phrase does not start with the word <i>because</i>, it is prepended automatically.
    /// </param>
    /// <param name="becauseArgs">
    /// Zero or more objects to format using the placeholders in <see paramref="because" />.
    /// </param>
    /// <returns>The same <see cref="HeadersAssertions"/> group for the header under test.</returns>
    [CustomAssertion]
    public AndConstraint<HeadersAssertions> BeValues(IEnumerable<string> expectedValues,
        string because = "", params object[] becauseArgs)
    {
        Guard.ThrowIfArgumentIsNull(expectedValues, nameof(expectedValues), "Cannot verify an HTTP header to be a collection of expected values against a <null> collection. Use And.BeEmpty to test if the HTTP header has no values.");
        if (!expectedValues.Any())
        {
            throw new ArgumentException("Cannot verify an HTTP header to be a collection of expected values against an empty collection. Use And.BeEmpty to test if the HTTP header has no values.", nameof(expectedValues));
        }

        var values = Subject
            .GetHeaders()
            .FirstOrDefault(c => string.Equals(c.Key, Header, StringComparison.OrdinalIgnoreCase))
            .Value;

        string[] failures;

        using (var scope = new AssertionScope())
        {
            values.Should().BeEquivalentTo(expectedValues);

            failures = scope.Discard();
        }

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(failures.Length == 0)
                    .FailWith("Expected {context:response} to contain " +
                              "the HTTP header {0} having values {1}, but the found values have differences{reason}. {2}",
                        Header,
                        expectedValues,
                        new HttpResponseDump(Subject!));

        return new AndConstraint<HeadersAssertions>(this);
    }

    /// <summary>
    /// Asserts that an existing HTTP header in an HTTP response has an expected value.
    /// </summary>
    /// <remarks>
    /// The header name is matched case-insensitively, as required by HTTP. The header must have exactly one non-empty
    /// value, and that whole value is compared with <paramref name="expectedValue"/>. For compatibility this
    /// single-value comparison ignores value casing but preserves whitespace; it is not a field-specific semantic
    /// comparison. A header with multiple values fails even when one of them matches. The assertion does not split
    /// values on commas: a header exposing <c>GET, POST</c> as one value matches <c>BeValue("GET, POST")</c>, not
    /// <c>BeValue("GET")</c>.
    /// </remarks>
    /// <param name="expectedValue">
    /// The expected value with which the HTTP header value list is compared.
    /// </param>
    /// <param name="because">
    /// A formatted phrase as is supported by <see cref="string.Format(string,object[])" /> explaining why the assertion
    /// is needed. If the phrase does not start with the word <i>because</i>, it is prepended automatically.
    /// </param>
    /// <param name="becauseArgs">
    /// Zero or more objects to format using the placeholders in <see paramref="because" />.
    /// </param>
    /// <returns>The same <see cref="HeadersAssertions"/> group for the header under test.</returns>
    [CustomAssertion]
    public AndConstraint<HeadersAssertions> BeValue(string expectedValue,
        string because = "", params object[] becauseArgs)
    {
        Guard.ThrowIfArgumentIsNullOrEmpty(expectedValue, nameof(expectedValue), "Cannot verify an HTTP header to be a value against a <null> or empty value. Use And.BeEmpty to test if the HTTP header has no value.");

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
            .BecauseOf(because, becauseArgs)
            .ForCondition(Subject.GetHeaderValues(Header).Count() == 1)
            .FailWith($$"""
                              Expected {context:response} to contain the {0} HTTP header and the value to be equivalent to "{{expectedValue}}", but found the header and has more or no values{reason}.{1}
                              """, Header, new HttpResponseDump(Subject!));

        var value = Subject.GetFirstHeaderValue(Header);

        string[] failures;

        using (var scope = new AssertionScope("header value"))
        {
            value.Should().BeEquivalentTo(expectedValue);

            failures = scope.Discard();
        }

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(failures.Length == 0)
                    .FailWith($$"""
                              Expected {context:response} to contain the {0} HTTP header and the {{ failures.FirstOrDefault()?.ReplaceFirstWithLowercase().TrimDot() }}{reason}.{1}
                              """, Header, new HttpResponseDump(Subject!));

        return new AndConstraint<HeadersAssertions>(this);
    }

    /// <summary>
    /// Returns the type of the subject the assertion applies on.
    /// </summary>
    protected override string Identifier => "Header";
}

public partial class HttpResponseMessageAssertions
{
    /// <summary>
    /// Asserts that an HTTP response has a named header.
    /// </summary>
    /// <remarks>The header name is matched case-insensitively, as required by HTTP.</remarks>
    /// <param name="expectedHeader">
    /// The expected header with which the HTTP headers list is matched.
    /// </param>
    /// <param name="because">
    /// A formatted phrase as is supported by <see cref="string.Format(string,object[])" /> explaining why the assertion
    /// is needed. If the phrase does not start with the word <i>because</i>, it is prepended automatically.
    /// </param>
    /// <param name="becauseArgs">
    /// Zero or more objects to format using the placeholders in <see paramref="because" />.
    /// </param>
    /// <returns>
    /// A <see cref="HeadersAssertions"/> bound to <paramref name="expectedHeader"/>. Its header assertions can be
    /// chained from <c>And</c>, and the general <see cref="HttpResponseMessageAssertions"/> assertions remain
    /// available because the group derives from this type.
    /// </returns>
    /// <seealso cref="HeadersAssertions"/>
    /// <seealso cref="NotHaveHeader"/>
    [CustomAssertion]
    public AndConstraint<HeadersAssertions> HaveHeader(string expectedHeader,
        string because = "", params object[] becauseArgs)
    {
        Guard.ThrowIfArgumentIsNull(expectedHeader, nameof(expectedHeader), "Cannot verify having a header against a <null> header.");

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
            .BecauseOf(because, becauseArgs)
            .ForCondition(IsHeaderPresent(expectedHeader))
            .FailWith("Expected {context:response} to contain " +
                      "the HTTP header {0}, but no such header was found in the actual response{reason}.{1}",
                expectedHeader,
                new HttpResponseDump(Subject!));
#if FAV8
        return new AndConstraint<HeadersAssertions>(new HeadersAssertions(Subject, expectedHeader, CurrentAssertionChain));
#else
        return new AndConstraint<HeadersAssertions>(new HeadersAssertions(Subject, expectedHeader));
#endif
    }

    /// <summary>
    /// Asserts that an HTTP response does not have a named header.
    /// </summary>
    /// <remarks>The header name is matched case-insensitively, as required by HTTP.</remarks>
    /// <param name="expectedHeader">
    /// The expected header with which the HTTP headers list is matched.
    /// </param>
    /// <param name="because">
    /// A formatted phrase as is supported by <see cref="string.Format(string,object[])" /> explaining why the assertion
    /// is needed. If the phrase does not start with the word <i>because</i>, it is prepended automatically.
    /// </param>
    /// <param name="becauseArgs">
    /// Zero or more objects to format using the placeholders in <see paramref="because" />.
    /// </param>
    /// <returns>
    /// The general <see cref="HttpResponseMessageAssertions"/> group, because no header is selected to continue
    /// asserting. Chain further general assertions from <c>And</c>.
    /// </returns>
    [CustomAssertion]
    public AndConstraint<HttpResponseMessageAssertions> NotHaveHeader(string expectedHeader,
        string because = "", params object[] becauseArgs)
    {
        Guard.ThrowIfArgumentIsNull(expectedHeader, nameof(expectedHeader), "Cannot verify not having a header against a <null> header.");

#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
            .BecauseOf(because, becauseArgs)
            .ForCondition(!IsHeaderPresent(expectedHeader))
            .FailWith("Expected {context:response} to not contain " +
                      "the HTTP header {0}, but the header was found in the actual response{reason}.{1}",
                expectedHeader,
                new HttpResponseDump(Subject!));

        return new AndConstraint<HttpResponseMessageAssertions>(this);
    }

    /// <summary>
    /// Asserts that an HTTP response does not have a Location header.
    /// </summary>
    /// <remarks>The HTTP field name is matched case-insensitively, as required by HTTP.</remarks>
    /// <param name="because">
    /// A formatted phrase as is supported by <see cref="string.Format(string,object[])" /> explaining why the assertion
    /// is needed. If the phrase does not start with the word <i>because</i>, it is prepended automatically.
    /// </param>
    /// <param name="becauseArgs">
    /// Zero or more objects to format using the placeholders in <see paramref="because" />.
    /// </param>
    /// <returns>
    /// The general <see cref="HttpResponseMessageAssertions"/> group, because no header is selected to continue
    /// asserting. Chain further general assertions from <c>And</c>.
    /// </returns>
    [CustomAssertion]
    public AndConstraint<HttpResponseMessageAssertions> NotHaveLocation(string because = "", params object[] becauseArgs)
    {
#if FAV8
        CurrentAssertionChain
#else
        Execute.Assertion
#endif
            .BecauseOf(because, becauseArgs)
            .ForCondition(!IsHeaderPresent("Location"))
            .FailWith("Expected {context:response} to not contain " +
                      "the Location HTTP header, but the header was found in the actual response{reason}.{0}",
                new HttpResponseDump(Subject!));

        return new AndConstraint<HttpResponseMessageAssertions>(this);
    }

    /// <summary>
    /// Checks if the expected header is present in the HTTP response headers.
    /// </summary>
    /// <param name="expectedHeader"></param>
    /// <returns></returns>
    protected bool IsHeaderPresent(string expectedHeader)
        => Subject
            .GetHeaders()
            .Any(c => string.Equals(c.Key, expectedHeader, StringComparison.OrdinalIgnoreCase));
}