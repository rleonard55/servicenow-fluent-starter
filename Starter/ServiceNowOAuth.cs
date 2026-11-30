using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ServiceNowFluent;

internal static partial class ServiceNowOAuth
{
    private const string CodePrompt = "Copy the code from the browser and paste it here:";
    private static readonly TimeSpan SdkTimeout = TimeSpan.FromSeconds(60);

    internal static async Task<(string Output, string Error)> Complete(Process child, string host,
        Func<Uri?, CancellationToken, Task<string?>> requestCode, CancellationToken token)
    {
        var ready = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = Capture(child.StandardOutput, ready, host, token);
        var errors = Capture(child.StandardError, null, host, token);
        var exit = child.WaitForExitAsync(token);

        if (await Task.WhenAny(ready.Task, exit).WaitAsync(SdkTimeout, token) == ready.Task && !exit.IsCompleted)
        {
            using var prompt = CancellationTokenSource.CreateLinkedTokenSource(token);
            var answer = requestCode(await ready.Task, prompt.Token);
            if (await Task.WhenAny(answer, exit) == exit)
                await prompt.CancelAsync();
            var code = await answer;
            token.ThrowIfCancellationRequested();
            if (!exit.IsCompleted && code is not null)
            {
                try
                {
                    await child.StandardInput.WriteLineAsync(code.AsMemory(), token);
                    await child.StandardInput.FlushAsync(token);
                    child.StandardInput.Close();
                }
                catch (IOException) when (child.HasExited) { }
            }
        }

        await exit.WaitAsync(SdkTimeout, token);
        await Task.WhenAll(output, errors).WaitAsync(SdkTimeout, token);
        // The SDK can log provider output. Only a fixed classification belongs in a shareable report.
        var transcript = TerminalCodes().Replace(await output + "\n" + await errors, "");
        var saved = child.ExitCode == 0 && transcript.Contains("Successfully stored credentials", StringComparison.OrdinalIgnoreCase);
        return saved ? ("The SDK reported saving the credentials.", "") : ("", DescribeFailure(transcript));
    }

    private static async Task<string> Capture(StreamReader reader, TaskCompletionSource<Uri?>? ready, string host,
        CancellationToken token)
    {
        const int tailSize = 8192;
        var tail = new StringBuilder();
        var buffer = new char[2048];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token)) > 0)
        {
            tail.Append(buffer, 0, count);
            if (tail.Length > tailSize)
                tail.Remove(0, tail.Length - tailSize);
            if (ready is { Task.IsCompleted: false })
            {
                var text = tail.ToString();
                if (text.Contains(CodePrompt, StringComparison.Ordinal))
                    ready.TrySetResult(ReadAuthorizationUrl(text, host));
            }
        }
        return tail.ToString();
    }

    private static Uri? ReadAuthorizationUrl(string output, string host)
    {
        var match = AuthorizationUrl().Match(output);
        return match.Success && Uri.TryCreate(match.Value, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
            && uri.Host.Equals(new Uri(host).Host, StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.Equals("/oauth_auth.do", StringComparison.Ordinal)
            ? uri : null;
    }

    private static string DescribeFailure(string output)
    {
        if (output.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase))
            return "ServiceNow rejected the authorization code (invalid_grant). Start a new sign-in and use its code.";
        if (output.Contains("invalid_client", StringComparison.OrdinalIgnoreCase)
            || output.Contains("unauthorized_client", StringComparison.OrdinalIgnoreCase))
            return "ServiceNow rejected the SDK OAuth client. Ask your administrator to verify the SDK OAuth configuration.";
        if (output.Contains("access_denied", StringComparison.OrdinalIgnoreCase))
            return "ServiceNow denied OAuth access. Check the account and the instance's OAuth permissions.";
        if (output.Contains("ENOTFOUND", StringComparison.OrdinalIgnoreCase)
            || output.Contains("ECONNREFUSED", StringComparison.OrdinalIgnoreCase)
            || output.Contains("ECONNRESET", StringComparison.OrdinalIgnoreCase)
            || output.Contains("ETIMEDOUT", StringComparison.OrdinalIgnoreCase))
            return "The SDK could not reach ServiceNow during sign-in. Check the connection and try again.";
        if (output.Contains("ExitPromptError", StringComparison.OrdinalIgnoreCase))
            return "The SDK closed its authorization-code prompt.";
        if (output.Contains("Access Token Error", StringComparison.OrdinalIgnoreCase))
            return "The SDK reported an OAuth token exchange error without a recognized reason.";
        return "The SDK did not report that it stored credentials.";
    }

    [GeneratedRegex(@"https://[^\s\x1b]+/oauth_auth\.do\?[^\s\x1b]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationUrl();

    [GeneratedRegex(@"\x1b\[[0-?]*[ -/]*[@-~]")]
    internal static partial Regex TerminalCodes();
}
