using HttpMessageFormatter;

#if AAV
namespace AwesomeAssertions.Web.Internal;
#else
namespace FluentAssertions.Web.Internal;
#endif

/// <summary>
/// Renders the HTTP response conversation lazily, at most once, using the response formatter options
/// that are current when the failure message is formatted. Keeping the dump out of the global formatter
/// collection means assertion execution never mutates it.
/// </summary>
internal sealed class HttpResponseDump
{
    private readonly HttpResponseMessage _response;
    private string? _rendered;

    public HttpResponseDump(HttpResponseMessage response)
    {
        _response = response;
    }

    public override string ToString()
    {
        return _rendered ??= _response.Format(AssertionsWebConfig.ResponseFormatterOptions);
    }
}
