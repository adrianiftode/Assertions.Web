using System.Text;

#if AAV
namespace AwesomeAssertions.Web.Internal;
#else
namespace FluentAssertions.Web.Internal;
#endif

/// <summary>
/// Renders the collected assertion failure messages exactly as the former <c>AssertionsFailuresFormatter</c>
/// did, without being registered in the global formatter collection.
/// </summary>
internal static class AssertionsFailuresRenderer
{
    public static string Render(IReadOnlyCollection<string> failuresMessages)
    {
        var messageBuilder = new StringBuilder();
        messageBuilder.AppendLine();
        messageBuilder.AppendLine();

        foreach (var failure in failuresMessages)
        {
            messageBuilder.AppendLine($"    - {failure.ReplaceFirstWithLowercase()}");
        }

        return messageBuilder.ToString();
    }
}

/// <summary>
/// Caches the registration-free rendering of the collected assertion failure messages so repeated
/// <see cref="ToString"/> calls render only once.
/// </summary>
internal sealed class AssertionsFailuresText
{
    private readonly IReadOnlyCollection<string> _failuresMessages;
    private string? _rendered;

    public AssertionsFailuresText(IReadOnlyCollection<string> failuresMessages)
    {
        _failuresMessages = failuresMessages;
    }

    public override string ToString()
    {
        return _rendered ??= AssertionsFailuresRenderer.Render(_failuresMessages);
    }
}
