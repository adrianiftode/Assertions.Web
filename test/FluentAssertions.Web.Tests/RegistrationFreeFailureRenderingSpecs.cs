#if !SH

#if AAV
using AwesomeAssertions.Formatting;
#else
using FluentAssertions.Formatting;
#endif
using System.Collections.Concurrent;
using System.Threading;
using HttpMessageFormatter;

#if AAV
namespace AwesomeAssertions.Web.Tests;
#else
namespace FluentAssertions.Web.Tests;
#endif

/// <summary>
/// Regression specs for the registration-free failure rendering introduced for issue #209. The library no longer
/// mutates the assertion framework's global formatter collection, so these specs also pin the behaviour that
/// replaced the former <c>HttpResponseMessageFormatter</c>/<c>AssertionsFailuresFormatter</c> auto-registration.
/// </summary>
public class RegistrationFreeFailureRenderingSpecs
{
    [Fact]
    public void A_status_failure_still_renders_the_response_dump_and_the_because_reason()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.OK);

        // Act
        Action act = () => response.Should().Be100Continue("because we want to test the reason");

        // Assert
        var message = act.Should().Throw<XunitException>().Which.Message;
        message.Should().Contain("because we want to test the reason");
        message.Should().Contain("The HTTP response was:");
    }

    [Fact]
    public void A_header_failure_still_renders_the_response_dump()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("text", Encoding.UTF8, "text/plain")
        };

        // Act
        Action act = () => response.Should().HaveHeader("Content-Type").And.Match("application/json");

        // Assert
        act.Should().Throw<XunitException>()
            .Which.Message.Should().Contain("The HTTP response was:");
    }

    [Fact]
    public void A_content_failure_still_renders_the_response_dump()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not empty")
        };

        // Act
        Action act = () => response.Should().BeEmpty();

        // Assert
        act.Should().Throw<XunitException>()
            .Which.Message.Should().Contain("The HTTP response was:");
    }

    [Fact]
    public void A_json_content_with_braces_and_escaped_characters_is_rendered_intact_in_the_dump()
    {
        // Arrange
        const string json = "{\"value\":\"{braces}\",\"escaped\":\"line1\\nline2\"}";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

        // Act
        Action act = () => response.Should().Be100Continue();

        // Assert
        var message = act.Should().Throw<XunitException>().Which.Message;
        message.Should().Contain("The HTTP response was:");
        message.Should().Contain("{braces}");
        message.Should().Contain("line1\\nline2");
    }

    [Fact]
    public void A_satisfy_failure_with_one_condition_renders_the_bullet_and_the_response_dump()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.OK);

        // Act
        Action act = () => response.Should().Satisfy(
            sut => sut.StatusCode.Should().Be(HttpStatusCode.BadRequest));

        // Assert
        var message = act.Should().Throw<XunitException>().Which.Message;
        message.Should().Contain("to satisfy one or more assertions");
        message.Should().Contain("    - ");
        message.Should().Contain("The HTTP response was:");
    }

    [Fact]
    public void A_satisfy_failure_with_multiple_conditions_renders_every_bullet_and_the_response_dump()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.OK);

        // Act
        Action act = () => response.Should().Satisfy(sut =>
        {
            sut.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            sut.Headers.AcceptRanges.Should().Contain("bytes");
        });

        // Assert
        var message = act.Should().Throw<XunitException>().Which.Message;
        CountBullets(message).Should().Be(2);
        message.Should().Contain("The HTTP response was:");
    }

    [Fact]
    public void A_nested_model_satisfy_failure_still_renders_the_bullet_and_the_response_dump()
    {
        // Arrange
        using var response = new HttpResponseMessage
        {
            Content = new StringContent(
                /*lang=json,strict*/ """{ "child": { "value": "actual" } }""",
                Encoding.UTF8,
                "application/json")
        };

        // Act
        Action act = () => response.Should().Satisfy<ParentModel>(
            model => model.Child!.Value.Should().Be("expected"));

        // Assert
        var message = act.Should().Throw<XunitException>().Which.Message;
        message.Should().Contain("to satisfy one or more model assertions");
        message.Should().Contain("    - ");
        message.Should().Contain("The HTTP response was:");
    }

    [Fact]
    public void A_passing_assertion_does_not_render_the_response_dump()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.Continue);
        var renderCount = 0;

        // Act
        using (AssertionsWebConfig.UseResponseFormatterOptions(new HttpResponseFormatterOptions
               {
                   ResponseFormatter = _ =>
                   {
                       Interlocked.Increment(ref renderCount);
                       return "SHOULD-NOT-RENDER";
                   }
               }))
        {
            response.Should().Be100Continue();
        }

        // Assert
        renderCount.Should().Be(0);
    }

    [Fact]
    public void A_failing_assertion_renders_the_response_dump_exactly_once()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        var renderCount = 0;

        // Act
        using (AssertionsWebConfig.UseResponseFormatterOptions(new HttpResponseFormatterOptions
               {
                   ResponseFormatter = _ =>
                   {
                       Interlocked.Increment(ref renderCount);
                       return "RENDERED-EXACTLY-ONCE";
                   }
               }))
        {
            Action act = () => response.Should().Be100Continue();

            act.Should().Throw<XunitException>()
                .Which.Message.Should().Contain("RENDERED-EXACTLY-ONCE");
        }

        // Assert
        renderCount.Should().Be(1);
    }

    [Fact]
    public void The_assertions_do_not_register_http_formatters_in_the_global_collection()
    {
        // Arrange
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        var before = Formatter.Formatters.ToArray();

        // Act
        Action act = () => response.Should().Be100Continue();
        act.Should().Throw<XunitException>();

        // Assert
        // The library must not mutate the global collection while executing assertions (#209). If it did, an
        // HttpResponseMessage formatter would appear here and concurrent formatting could race the registration.
        Formatter.Formatters.Should().Equal(before);
        Formatter.Formatters.Should().NotContain(formatter => formatter is HttpResponseMessageFormatter);
    }

    [Fact]
    public void Concurrent_failing_assertions_do_not_throw_or_register_formatters()
    {
        // Arrange
        var before = Formatter.Formatters.ToArray();
        var errors = new ConcurrentBag<Exception>();

        // Act - the first concurrent use of the assertion group used to run the static constructor that registered
        // the HTTP formatters, which raced the formatter enumeration during message formatting.
        Parallel.For(0, 200, _ =>
        {
            try
            {
                using var response = new HttpResponseMessage(HttpStatusCode.OK);
                Action act = () => response.Should().Be100Continue();
                act.Should().Throw<XunitException>();
            }
            catch (Exception exception)
            {
                errors.Add(exception);
            }
        });

        // Assert
        errors.Should().BeEmpty();
        Formatter.Formatters.Should().Equal(before);
        Formatter.Formatters.Should().NotContain(formatter => formatter is HttpResponseMessageFormatter);
    }

    [Fact]
    public void Concurrent_failing_assertions_do_not_mutate_the_formatter_collection_while_it_is_enumerated()
    {
        // Arrange
        var errors = new ConcurrentBag<Exception>();
        var stop = 0;
        var start = new ManualResetEventSlim(false);
        var threadCount = Math.Max(2, Environment.ProcessorCount);

        // Readers format ordinary assertion failures, which enumerates Formatter.Formatters. Before this
        // change the HTTP assertion group registered its formatters from a static constructor, so that
        // enumeration could observe a mutated collection and throw InvalidOperationException (#209).
        var readers = Enumerable.Range(0, threadCount).Select(_ => new Thread(() =>
        {
            start.Wait();

            while (Volatile.Read(ref stop) == 0)
            {
                try
                {
                    Action read = () => new[] { 1, 2 }.Should().Contain(3);
                    read.Should().Throw<XunitException>();
                }
                catch (Exception exception)
                {
                    errors.Add(exception);
                    return;
                }
            }
        })).ToArray();

        var writers = Enumerable.Range(0, threadCount).Select(_ => new Thread(() =>
        {
            start.Wait();

            try
            {
                for (var i = 0; i < 100 && Volatile.Read(ref stop) == 0; i++)
                {
                    using var response = new HttpResponseMessage(HttpStatusCode.OK);
                    Action act = () => response.Should().Be100Continue();
                    act.Should().Throw<XunitException>();
                }
            }
            catch (Exception exception)
            {
                errors.Add(exception);
            }
        })).ToArray();

        // Act
        foreach (var thread in readers)
        {
            thread.Start();
        }

        foreach (var thread in writers)
        {
            thread.Start();
        }

        start.Set();

        try
        {
            foreach (var thread in writers)
            {
                thread.Join();
            }
        }
        finally
        {
            Volatile.Write(ref stop, 1);

            foreach (var thread in readers)
            {
                thread.Join();
            }
        }

        // Assert
        errors.Should().BeEmpty();
        Formatter.Formatters.Should().NotContain(formatter => formatter is HttpResponseMessageFormatter);
    }

    [Fact]
    public void The_assertions_failures_text_renders_the_same_bullets_as_the_removed_formatter()
    {
        // Arrange
        var failures = new[] { "Expected A.", "Expected B." };
        var expected =
            Environment.NewLine + Environment.NewLine +
            "    - expected A." + Environment.NewLine +
            "    - expected B." + Environment.NewLine;

        // Act
        var text = new AssertionsFailuresText(failures);

        // Assert
        text.ToString().Should().Be(expected);
    }

    [Fact]
    public void The_assertions_failures_text_renders_only_once()
    {
        // Arrange
        var text = new AssertionsFailuresText(new[] { "Expected A." });

        // Act
        var first = text.ToString();
        var second = text.ToString();

        // Assert
        second.Should().BeSameAs(first);
    }

    [Fact]
    public void Use_line_breaks_true_keeps_the_accepted_fl_6_trailing_newline_difference()
    {
        // Arrange - two distinct responses, because formatting reads (and can annotate) the content.
        using var rawResponse = CreateJsonResponse();
        using var formattedResponse = CreateJsonResponse();
        var options = new FormattingOptions { UseLineBreaks = true };
        var raw = new HttpResponseDump(rawResponse).ToString();

        // Act
        var formatted = Formatter.ToString(new HttpResponseDump(formattedResponse), options);

        // Assert
        // FluentAssertions 6.x appends the graph line terminator through AddLine; 7.x and later (and
        // AwesomeAssertions) use AddFragmentOnNewLine, which is a no-op on the empty graph. The extra newline on
        // FluentAssertions 6.x is an accepted, cosmetic difference of the registration-free rendering.
        var majorVersion = typeof(FormattingOptions).Assembly.GetName().Version!.Major;
        var expected = majorVersion == 6 ? raw + Environment.NewLine : raw;
        formatted.Should().Be(expected);
    }

    private static HttpResponseMessage CreateJsonResponse() => new(HttpStatusCode.OK)
    {
        Content = new StringContent(/*lang=json,strict*/ """{ "id": 1 }""", Encoding.UTF8, "application/json")
    };

    private static int CountBullets(string message)
        => message
            .Split('\n')
            .Count(line => line.StartsWith("    - ", StringComparison.Ordinal));

    private class ParentModel
    {
        public ChildModel? Child { get; set; }
    }

    private class ChildModel
    {
        public string? Value { get; set; }
    }
}

#endif
