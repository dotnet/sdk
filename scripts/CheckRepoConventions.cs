#!/usr/bin/env dotnet

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Checks repository conventions that are simple enough to enforce mechanically.
// Each rule first runs against samples that must pass and fail, then against the repository.

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

bool selfTestOnly = args is ["--self-test"];
if (args.Length != 0 && !selfTestOnly)
{
    Console.Error.WriteLine("Usage: dotnet scripts/CheckRepoConventions.cs [-- --self-test]");
    return 2;
}

string repoRoot = Git("rev-parse", "--show-toplevel").Trim();
bool githubActions = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

(string File, string Text)[] bad =
[
    ("AGENTS.md", "First sentence. Second sentence.\n"),
    ("AGENTS.md", "A sentence that is\nwrapped across lines.\n"),
    ("AGENTS.md", "- First sentence. Second sentence.\n"),
    ("AGENTS.md", "- A sentence that is\n  wrapped across lines.\n"),
];

(string File, string Text)[] good =
[
    ("AGENTS.md", "First sentence.\nSecond sentence.\n"),
    ("AGENTS.md", "- First sentence.\n  Second sentence.\n"),
    ("AGENTS.md", "Use e.g. for examples, i.e. for clarification, vs. for comparison, etc.\n"),
    ("AGENTS.md", "Use .NET 10.0 and edit file.md.\n"),
    ("AGENTS.md", "Run `dotnet build`.\nNext sentence.\n"),
    ("AGENTS.md", "Read [the docs.](https://example.com/a.b?q=x).\nNext sentence.\n"),
    ("AGENTS.md", "The following items are:\n- One\n- Two\n"),
    ("SKILL.md", "---\ndescription: First sentence. Second sentence.\n---\nBody sentence.\n"),
    ("AGENTS.md", "# First sentence. Second sentence.\n"),
    ("AGENTS.md", "<!-- First sentence. Second sentence. -->\n"),
    ("AGENTS.md", "[ref]: https://example.com/a.b\n"),
    ("AGENTS.md", "| First sentence. | Second sentence. |\n"),
    ("AGENTS.md", "```\nFirst sentence. Second sentence.\n```\n"),
    ("AGENTS.md", "    First sentence. Second sentence.\n"),
    ("AGENTS.md", "- First item\n- Second item\n"),
    ("AGENTS.md", "> 1. First item.\n>    Continuation.\n> 2. Second item\n"),
    ("AGENTS.md", "(Parenthesized sentence.)\n**Bold sentence.**\n"),
];

List<string> problems = [];
foreach ((string file, string text) in bad)
{
    if (!CheckMarkdown(text).Any())
    {
        problems.Add($"self-test: expected a violation for bad sample {file}");
    }
}

foreach ((string file, string text) in good)
{
    if (CheckMarkdown(text).Any())
    {
        problems.Add($"self-test: expected no violation for good sample {file}");
    }
}

foreach (string file in selfTestOnly ? [] : ListFiles())
{
    string text = File.ReadAllText(Path.Combine(repoRoot, file));
    foreach (Violation violation in CheckMarkdown(text))
    {
        problems.Add($"{file}:{violation.Line}: {violation.Message}");
        if (githubActions)
        {
            Console.WriteLine($"::error file={file},line={violation.Line}::Agent-facing Markdown uses one sentence per line: {violation.Message}");
        }
    }
}

Console.WriteLine($"{(problems.Count == 0 ? "PASS" : "FAIL")}  Agent-facing Markdown uses one sentence per line");
foreach (string problem in problems)
{
    Console.WriteLine($"      {problem}");
}

return problems.Count == 0 ? 0 : 1;

IEnumerable<string> ListFiles() =>
    Git("ls-files", "-z", "--",
        "AGENTS.md",
        "**/AGENTS.md",
        ".agents/**/*.md",
        ":!eng/common/**")
        .Split('\0', StringSplitOptions.RemoveEmptyEntries)
        .Where(file => File.Exists(Path.Combine(repoRoot, file)));

string Git(params string[] arguments)
{
    ProcessStartInfo startInfo = new("git") { RedirectStandardOutput = true, UseShellExecute = false };
    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }

    using Process process = Process.Start(startInfo)!;
    string output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"git {string.Join(' ', arguments)} exited with {process.ExitCode}.");
    }

    return output;
}

static IEnumerable<Violation> CheckMarkdown(string text)
{
    string[] lines = text.Replace("\r\n", "\n").Split('\n');
    List<LineInfo> prose = [];
    bool frontMatter = lines.Length > 0 && lines[0].Trim() == "---";
    bool fencedCode = false;
    char fenceCharacter = '\0';
    bool htmlComment = false;
    int paragraph = 0;
    int? listContentIndent = null;
    string? blockQuotePrefix = null;

    for (int index = 0; index < lines.Length; index++)
    {
        string line = lines[index];
        string trimmed = line.TrimStart();

        if (frontMatter)
        {
            if (index > 0 && trimmed == "---")
            {
                frontMatter = false;
            }

            paragraph++;
            continue;
        }

        if (TryFence(trimmed, out char currentFence))
        {
            if (!fencedCode)
            {
                fencedCode = true;
                fenceCharacter = currentFence;
            }
            else if (currentFence == fenceCharacter)
            {
                fencedCode = false;
            }

            paragraph++;
            continue;
        }

        if (fencedCode)
        {
            continue;
        }

        if (htmlComment || trimmed.StartsWith("<!--", StringComparison.Ordinal))
        {
            htmlComment = !line.Contains("-->", StringComparison.Ordinal);
            paragraph++;
            continue;
        }

        if (string.IsNullOrWhiteSpace(line))
        {
            paragraph++;
            listContentIndent = null;
            blockQuotePrefix = null;
            continue;
        }

        Match list = Regex.Match(line, @"^(?<prefix>\s*(?:[-+*]|\d+[.)])\s+)(?<text>.*)$");
        if (list.Success)
        {
            paragraph++;
            listContentIndent = list.Groups["prefix"].Length;
            blockQuotePrefix = null;
            AddProse(prose, index, paragraph, list.Groups["text"].Value);
            continue;
        }

        Match quote = Regex.Match(line, @"^(?<prefix>\s*(?:>\s*)+)(?<text>.*)$");
        if (quote.Success)
        {
            string prefix = quote.Groups["prefix"].Value;
            Match quotedList = Regex.Match(quote.Groups["text"].Value, @"^(?:[-+*]|\d+[.)])\s+(?<text>.*)$");
            if (blockQuotePrefix != prefix || quotedList.Success)
            {
                paragraph++;
                blockQuotePrefix = prefix;
            }

            listContentIndent = null;
            AddProse(prose, index, paragraph, quotedList.Success ? quotedList.Groups["text"].Value : quote.Groups["text"].Value);
            continue;
        }

        int indentation = line.Length - trimmed.Length;
        if (listContentIndent is int contentIndent && indentation >= contentIndent)
        {
            if (indentation >= contentIndent + 4)
            {
                paragraph++;
                continue;
            }

            AddProse(prose, index, paragraph, line[contentIndent..]);
            continue;
        }

        listContentIndent = null;
        blockQuotePrefix = null;
        if (indentation >= 4
            || trimmed.StartsWith("#", StringComparison.Ordinal)
            || trimmed.StartsWith("|", StringComparison.Ordinal)
            || Regex.IsMatch(trimmed, @"^\[[^\]]+\]:"))
        {
            paragraph++;
            continue;
        }

        AddProse(prose, index, paragraph, line);
    }

    foreach (LineInfo line in prose)
    {
        if (HasMultipleSentences(line.Text))
        {
            yield return new(line.Line, "split the sentences so each is on its own line");
        }
    }

    for (int index = 0; index + 1 < prose.Count; index++)
    {
        LineInfo current = prose[index];
        LineInfo next = prose[index + 1];
        if (current.Paragraph == next.Paragraph
            && current.Line + 1 == next.Line
            && !EndsComplete(current.Text))
        {
            yield return new(current.Line, "join the wrapped sentence onto one line");
        }
    }
}

static void AddProse(List<LineInfo> lines, int zeroBasedLine, int paragraph, string text)
{
    if (!string.IsNullOrWhiteSpace(text))
    {
        lines.Add(new(zeroBasedLine + 1, paragraph, text));
    }
}

static bool TryFence(string trimmed, out char fence)
{
    fence = trimmed.FirstOrDefault();
    if (fence != '`' && fence != '~')
    {
        return false;
    }

    int length = 0;
    while (length < trimmed.Length && trimmed[length] == fence)
    {
        length++;
    }

    return length >= 3;
}

static bool HasMultipleSentences(string text)
{
    string masked = MaskIgnoredText(text);
    return Regex.IsMatch(masked, @"[.!?][ \t]+\S");
}

static bool EndsComplete(string text)
{
    string masked = MaskIgnoredText(text).TrimEnd();
    while (masked.Length > 0 && masked[^1] is ')' or ']' or '}' or '"' or '\'' or '*' or '_' or '`')
    {
        masked = masked[..^1].TrimEnd();
    }

    return masked.EndsWith('.')
        || masked.EndsWith('?')
        || masked.EndsWith('!')
        || masked.EndsWith(':');
}

static string MaskIgnoredText(string text)
{
    string masked = Regex.Replace(text, @"(`+)[\s\S]*?\1", match => new string(' ', match.Length));
    masked = Regex.Replace(masked, @"(?<=\])\([^)\n]*\)", match => new string(' ', match.Length));
    masked = Regex.Replace(masked, @"\b(e\.g\.|i\.e\.|vs\.|etc\.|cf\.|Fig\.)", match => new string(' ', match.Length), RegexOptions.IgnoreCase);
    masked = Regex.Replace(masked, @"\b\d+(?:\.\d+)+\b", match => new string(' ', match.Length));
    masked = Regex.Replace(masked, @"\b[\w-]+\.[A-Za-z0-9]{1,10}\b", match => new string(' ', match.Length));
    return masked;
}

record LineInfo(int Line, int Paragraph, string Text);
record Violation(int Line, string Message);
