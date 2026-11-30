using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ServiceNowFluent;

internal sealed partial class FailureReport
{
    internal string Summary { get; }
    internal string Details { get; }

    internal FailureReport(string operation, string step, Exception error, IEnumerable<string?>? privateValues = null)
    {
        var errors = new List<Exception>();
        for (var current = error; current is not null; current = current.InnerException)
            errors.Add(current);

        var values = (privateValues ?? []).Concat(errors.OfType<ToolProcess.ToolFailure>().SelectMany(failure => GitHubNames(failure.Result)))
            .Concat([Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName])
            .Where(value => !string.IsNullOrWhiteSpace(value) && value.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(value => value!.Length)
            .ToArray();
        string Safe(string text) => Redact(text, values);

        Summary = Safe(error.Message.Split('\n', 2)[0].TrimEnd('\r'));
        var version = typeof(FailureReport).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        var report = new StringBuilder()
            .AppendLine($"ServiceNow Fluent Starter {version}")
            .AppendLine($"Time (UTC): {DateTimeOffset.UtcNow:O}")
            .AppendLine($"Platform: {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})")
            .AppendLine($"Operation: {Safe(operation)}")
            .AppendLine($"Last step: {Safe(step)}");

        foreach (var detail in errors)
        {
            report.AppendLine().AppendLine($"{detail.GetType().Name} (0x{detail.HResult:X8}): {Safe(detail.Message)}");
            if (detail is ToolProcess.ToolFailure failure)
            {
                var tool = failure.Result;
                report.AppendLine($"Command: {Safe(tool.Executable + " " + string.Join(' ', tool.Arguments.Select(FormatArgument)))}");
                report.AppendLine($"Exit code: {tool.ExitCode}");
                if (tool.Interactive)
                    report.AppendLine("The tool displayed its output in the interactive sign-in console.");
                AppendOutput(report, "stderr", Safe(tool.Error));
                AppendOutput(report, "stdout", Safe(tool.Output));
            }
            if (detail.StackTrace is { Length: > 0 } trace)
                report.AppendLine(Safe(trace));
        }
        Details = report.ToString();
    }

    private static string FormatArgument(string argument) => argument.Any(char.IsWhiteSpace) ? $"\"{argument}\"" : argument;

    private static IEnumerable<string> GitHubNames(ToolProcess.Result tool)
    {
        if (!tool.Executable.Equals("gh.exe", StringComparison.OrdinalIgnoreCase))
            yield break;
        var reference = tool.Arguments is ["repo", "create", var repository, ..] ? repository :
            tool.Arguments.FirstOrDefault(argument => argument.StartsWith("repos/", StringComparison.Ordinal))?["repos/".Length..];
        if (reference?.Split('/') is [var owner, var name, ..])
        {
            yield return owner;
            yield return name;
        }
    }

    private static void AppendOutput(StringBuilder report, string label, string output)
    {
        const int limit = 16000;
        if (string.IsNullOrWhiteSpace(output))
            return;
        report.AppendLine($"{label}:");
        if (output.Length > limit)
        {
            report.AppendLine(output[..(limit / 2)]);
            report.AppendLine("[… output shortened …]");
            report.AppendLine(output[^(limit / 2)..].TrimEnd());
        }
        else
            report.AppendLine(output.TrimEnd());
    }

    private static string Redact(string text, IEnumerable<string?> values)
    {
        text = AnsiEscape().Replace(text, "");
        text = ConfidentialHeader().Replace(text, "$1[redacted]");
        text = UrlCredentials().Replace(text, "$1[redacted]@");
        text = UrlQuery().Replace(text, "$1?[redacted]");
        text = SecretField().Replace(text, "$1[redacted]");
        text = Token().Replace(text, "[redacted token]");
        text = ServiceNowHost().Replace(text, "[instance].service-now.com");
        text = ServiceNowScope().Replace(text, "[ServiceNow scope]");
        text = WindowsProfile().Replace(text, "[user profile]");
        foreach (var value in values)
        {
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(value!)}(?![\p{{L}}\p{{N}}_])",
                "[redacted]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        return text;
    }

    [GeneratedRegex(@"\x1b\[[0-?]*[ -/]*[@-~]")]
    private static partial Regex AnsiEscape();
    [GeneratedRegex(@"(?im)^(\s*(?:authorization|proxy-authorization|cookie|set-cookie)\s*:\s*)[^\r\n]+")]
    private static partial Regex ConfidentialHeader();
    [GeneratedRegex("""(?i)(https?://)[^/\s"'@]+@""")]
    private static partial Regex UrlCredentials();
    [GeneratedRegex("""(?i)(https?://[^\s"'<>?]+)\?[^\s"'<>]+""")]
    private static partial Regex UrlQuery();
    [GeneratedRegex("""(?i)((?:password|username|client[_-]?secret|access[_-]?token|refresh[_-]?token|_authToken|api[_-]?key|authorization[_-]?code)["']?\s*[:=]\s*)(?:"[^"]*"|'[^']*'|[^\s&,;}]+)""")]
    private static partial Regex SecretField();
    [GeneratedRegex(@"(?i)\b(?:gh[pousr]_[a-z0-9]{16,}|github_pat_[a-z0-9_]{16,}|Bearer\s+[a-z0-9._~+/-]{12,})")]
    private static partial Regex Token();
    [GeneratedRegex(@"(?i)\b[a-z0-9][a-z0-9-]*\.service-now\.com\b")]
    private static partial Regex ServiceNowHost();
    [GeneratedRegex(@"(?i)\bx_[a-z0-9]+(?:_[a-z0-9_]*)?\b")]
    private static partial Regex ServiceNowScope();
    [GeneratedRegex("""(?i)\b[a-z]:[/\\]Users[/\\][^/\\\r\n"']+""")]
    private static partial Regex WindowsProfile();
}
