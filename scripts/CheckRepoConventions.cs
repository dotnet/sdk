#!/usr/bin/env dotnet

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Checks repository conventions that are simple enough to enforce mechanically, so agent and
// contributor docs do not have to restate them. Each rule first runs against samples that must
// pass and fail, then against the repository.
// Usage: dotnet scripts/CheckRepoConventions.cs [-- --base <commit>]
// --base also checks that files changed since <commit> keep an existing UTF-8 byte order mark.

// CI installs only the repo's pinned SDK, so run on the newer runtime that it ships.
#:property RollForward=Major
#:property PublishAot=false
#:property ManagePackageVersionsCentrally=false
#:package YamlDotNet@16.3.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

string? baseRef = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--base" && i + 1 < args.Length)
    {
        baseRef = args[++i];
    }
    else
    {
        Console.Error.WriteLine("Usage: dotnet scripts/CheckRepoConventions.cs [-- --base <commit>]");
        return 2;
    }
}

string repoRoot = Git("rev-parse", "--show-toplevel").Trim();
// Arcade defines NetCurrent as net<major>.0 for its own major version.
Match arcadeVersion = Regex.Match(File.ReadAllText(Path.Combine(repoRoot, "global.json")), @"""Microsoft\.DotNet\.Arcade\.Sdk""\s*:\s*""(\d+)\.");
if (!arcadeVersion.Success)
{
    Console.Error.WriteLine("Could not find the Microsoft.DotNet.Arcade.Sdk version in global.json.");
    return 2;
}
string netCurrent = $"net{arcadeVersion.Groups[1].Value}.0";
bool githubActions = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

const string SessionIdName = "DOTNET_CLI_TELEMETRY_SESSIONID";
const string GhaSessionId = "gha-${{ github.repository_id }}-${{ github.run_id }}-${{ github.run_attempt }}";
const string AzdoSessionId = "azdo-$(System.CollectionId)-$(System.TeamProjectId)-$(Build.BuildId)";

// A non-comment line that starts the .NET SDK, directly or through a repo script or setup task.
Regex runsDotnet = new(@"^[^#\n]*(\bdotnet(\.exe|\.sh|\.cmd)?[ \t]+[a-z][\w-]*|\.dotnet/dotnet|\b(build|restore)\.(sh|cmd|ps1)\b|eng/common/dotnet\.|setup-dotnet@|UseDotNet@)", RegexOptions.Multiline);

Dictionary<string, string> sampleFiles = new()
{
    ["eng/pipelines/templates/jobs/build.yml"] = "jobs:\n- job: Build\n  steps:\n  - template: ../steps/build.yml\n",
    ["eng/pipelines/templates/steps/build.yml"] = "steps:\n- script: ./build.sh\n",
};

const string TwoJobs = "  a:\n    steps:\n      - run: dotnet build\n  b:\n    steps:\n      - run: dotnet test\n";

Rule[] rules =
[
    new(
        "GitHub Actions workflows that run dotnet set DOTNET_CLI_TELEMETRY_SESSIONID",
        [".github/workflows/*.yml", ":!.github/workflows/*.lock.yml"],
        (text, _, _) => !runsDotnet.IsMatch(text) || WorkflowSetsSessionId(LoadYaml(text))
            ? []
            : [new(1, $"set '{SessionIdName}: {GhaSessionId}' in the workflow-level env (job-level env is enough for a single-job workflow)")],
        Bad:
        [
            ("w.yml", "on: push\njobs:\n  a:\n    steps:\n      - run: dotnet build\n"),
            ("w.yml", $"on: push\nenv:\n  # {SessionIdName}: {GhaSessionId}\njobs:\n{TwoJobs}"),
            ("w.yml", $"on: push\njobs:\n  a:\n    env:\n      {SessionIdName}: {GhaSessionId}\n    steps:\n      - run: dotnet build\n  b:\n    steps:\n      - run: dotnet test\n"),
            ("w.yml", $"on: push\njobs:\n  a:\n    steps:\n      - run: dotnet build\n        env:\n          {SessionIdName}: {GhaSessionId}\n"),
        ],
        Good:
        [
            ("w.yml", $"on: push\nenv:\n  {SessionIdName}: {GhaSessionId}\njobs:\n{TwoJobs}"),
            ("w.yml", $"on: push\njobs:\n  a:\n    env:\n      {SessionIdName}: {GhaSessionId}\n    steps:\n      - run: ./build.sh\n"),
            ("x.yml", "on: push\njobs:\n  a:\n    steps:\n      - run: npx markdown-link-check # not dotnet build\n"),
        ]),
    new(
        "Azure DevOps pipeline entry points that run dotnet set DOTNET_CLI_TELEMETRY_SESSIONID",
        [".vsts-*.yml", "eng/pipelines/*.yml"],
        (text, file, repo) => !Regex.IsMatch(text, "^(trigger|pr|schedules):", RegexOptions.Multiline)
            || !RunsDotnet(text, file, repo, [])
            || PipelineSetsSessionId(LoadYaml(text))
            ? []
            : [new(1, $"add the pipeline-level variable {SessionIdName}: {AzdoSessionId}")],
        Bad:
        [
            ("p.yml", "trigger: none\nsteps:\n- task: UseDotNet@2\n"),
            ("p.yml", "pr:\n  branches:\n    include: ['*']\njobs:\n- template: /eng/pipelines/templates/jobs/build.yml@self\n"),
            ("p.yml", $"trigger: none\nvariables:\n# - name: {SessionIdName}\n#   value: {AzdoSessionId}\n- name: Other\n  value: x\nsteps:\n- script: ./build.sh\n"),
        ],
        Good:
        [
            ("p.yml", $"trigger: none\nvariables:\n- template: /eng/common/templates/variables/pool-providers.yml\n- name: {SessionIdName}\n  value: {AzdoSessionId}\njobs:\n- template: /eng/pipelines/templates/jobs/build.yml@self\n"),
            ("p.yml", $"trigger: none\nvariables:\n  {SessionIdName}: {AzdoSessionId}\nsteps:\n- script: ./build.sh\n"),
            ("g.yml", "pr:\n  branches: ['*']\njobs:\n- job: Green\n  pool: server\n"),
        ]),
    new(
        "External GitHub Actions are pinned to a full commit SHA with the tag in a comment",
        [".github/workflows/*.yml", ".github/actions/**/*.yml", ":!.github/workflows/*.lock.yml"],
        (text, _, _) => Find(text, @"^\s*-?\s*uses:\s*['""]?(?<ref>[^\s'""#]+)['""]?(?<rest>.*)$")
            .Where(m => !m.Match.Groups["ref"].Value.StartsWith("./") && !m.Match.Groups["ref"].Value.StartsWith("docker://")
                && !(Regex.IsMatch(m.Match.Groups["ref"].Value, "@[0-9a-f]{40}$") && Regex.IsMatch(m.Match.Groups["rest"].Value, @"#\s*\S")))
            .Select(m => new Violation(m.Line, $"pin '{m.Match.Groups["ref"].Value}' as owner/action@<40-hex-sha> # vX.Y.Z")),
        Bad: [("w.yml", "    - uses: actions/checkout@v4\n"), ("x.yml", "    - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1\n")],
        Good: [("w.yml", "    - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1\n    - uses: ./.github/actions/x\n")]),
    new(
        "Verify *.received.* snapshot files are not committed",
        ["*.received.*"],
        (_, _, _) => [new(1, "promote the intended output to *.verified.* and delete the received file")],
        Bad: [("a.received.txt", "x")],
        Good: []),
    new(
        $"src and test projects use $(SdkTargetFramework) instead of hard-coding {netCurrent}",
        ["src/**/*.csproj", "src/**/*.props", "test/**/*.csproj", ":!test/TestAssets/**", ":!**/Approvals/**", ":!**/Snapshots/**"],
        (text, _, _) => Find(text, $@"<TargetFrameworks?>[^<]*\b{Regex.Escape(netCurrent)}\b")
            .Select(m => new Violation(m.Line, "use $(SdkTargetFramework) (test assets use $(CurrentTargetFramework))")),
        Bad: [("a.csproj", $"<TargetFramework>{netCurrent}</TargetFramework>")],
        Good: [("a.csproj", "<TargetFrameworks>$(SdkTargetFramework);net472</TargetFrameworks>")]),
    new(
        "Projects use MSTest's built-in combinatorial data, not Combinatorial.MSTest",
        ["*.csproj", "*.props", "*.targets", ":!test/TestAssets/**"],
        (text, _, _) => Find(text, @"Combinatorial\.MSTest")
            .Select(m => new Violation(m.Line, "use Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial instead")),
        Bad: [("a.csproj", "<PackageReference Include=\"Combinatorial.MSTest\" />")],
        Good: [("a.csproj", "<PackageReference Include=\"MSTest\" />")]),
    new(
        "Containers Resource.GetString/FormatString take nameof(Strings.X), not the localized value",
        ["src/Containers/**/*.cs"],
        (text, _, _) => Find(text, @"\bResource\.(GetString|FormatString)\(\s*Strings\.(?<name>\w+)")
            .Select(m => new Violation(m.Line, $"use nameof(Strings.{m.Match.Groups["name"].Value})")),
        Bad: [("a.cs", "Resource.FormatString(Strings.Foo, x);")],
        Good: [("a.cs", "Resource.FormatString(nameof(Strings.Foo), x);")]),
    new(
        "NetAnalyzers create descriptors with DiagnosticDescriptorHelper.Create",
        ["src/Microsoft.CodeAnalysis.NetAnalyzers/src/**/*.cs", ":!**/DiagnosticDescriptorHelper.cs", ":!**/DiagnosticExtensions.cs"],
        (text, _, _) => Find(text, @"^(?!\s*//).*\bnew\s+(Microsoft\.CodeAnalysis\.)?DiagnosticDescriptor\s*\(")
            .Select(m => new Violation(m.Line, "DiagnosticDescriptorHelper.Create derives the help link and tags from the ID")),
        Bad: [("a.cs", "var d = new DiagnosticDescriptor(\"CA1\", t);")],
        Good: [("a.cs", "var d = DiagnosticDescriptorHelper.Create(\"CA1\");\n// new DiagnosticDescriptor(\n")]),
    new(
        "AnalyzerReleases rows link the documentation page for their own rule ID",
        ["src/Microsoft.CodeAnalysis.NetAnalyzers/src/**/AnalyzerReleases.*.md"],
        (text, _, _) => Find(text, @"^(?<id>CA\d{4})\s*\|.*quality-rules/(?<doc>ca\d{4})\b")
            .Where(m => m.Match.Groups["id"].Value.ToLowerInvariant() != m.Match.Groups["doc"].Value)
            .Select(m => new Violation(m.Line, $"{m.Match.Groups["id"].Value} links to quality-rules/{m.Match.Groups["doc"].Value}; use quality-rules/{m.Match.Groups["id"].Value.ToLowerInvariant()}")),
        Bad: [("AnalyzerReleases.Unshipped.md", "CA2000 | Usage | Warning | X, [Documentation](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2001)")],
        Good: [("AnalyzerReleases.Unshipped.md", "CA2000 | Usage | Warning | X, [Documentation](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)")]),
    new(
        "Repository skills follow the agentskills.io format",
        [".agents/skills/**"],
        (text, file, _) => CheckSkillFile(text, file),
        Bad:
        [
            (".agents/skills/demo/SKILL.md", "---\nname: other\ndescription: Demo.\n---\n"),
            (".agents/skills/demo/SKILL.md", "---\nname: demo\ndescription: Demo.\n---\n## When to use this skill\n"),
            (".agents/skills/demo/SKILL.md", $"---\nname: demo\ndescription: >-\n  {new string('x', 1025)}\n---\n"),
            (".agents/skills/demo/SKILL.md", $"---\nname: demo\ndescription: Demo.\n---\n{string.Concat(Enumerable.Repeat("x\n", 500))}"),
            (".agents/skills/demo/scripts/run.sh", "echo hi"),
            (".agents/skills/demo/SKILL.md", "---\nname: demo\ndescription: []\n---\n"),
            (".agents/skills/demo/SKILL.md", "---\nname: demo\ndescription: [unterminated\n---\n"),
            (".agents/skills/demo/SKILL.md", "---\nname: demo\n---\n"),
        ],
        Good:
        [
            (".agents/skills/demo/SKILL.md", "---\nname: demo\ndescription: >-\n  Does a thing. Use when\n  asked.\n---\nBody\n"),
            (".agents/skills/demo/scripts/run.ps1", "Write-Host hi"),
            (".agents/skills/demo/SKILL.md", "---\nname: demo # matches the folder\ndescription: \"Does a thing: use when asked.\"\n---\n"),
        ]),
    new(
        // Skills and custom agents also cite paths in other repositories, so only AGENTS.md files are checked.
        "Repository paths cited in AGENTS.md files exist",
        ["AGENTS.md", "**/AGENTS.md", ":!eng/common/**"],
        (text, file, repo) => Find(text, @"`(?<p>(src|test|eng|documentation|scripts|\.github|\.agents)/[^`*{}<>$|\s]+)`")
            .Where(m =>
            {
                string cited = Regex.Replace(m.Match.Groups["p"].Value, @"(:\d+(-\d+)?|#.*)$", "").TrimEnd('/', '.', ',', ')');
                string? dir = Path.GetDirectoryName(file);
                return !repo.Exists(cited) && !repo.Exists(string.IsNullOrEmpty(dir) ? cited : $"{dir.Replace('\\', '/')}/{cited}");
            })
            .Select(m => new Violation(m.Line, $"'{m.Match.Groups["p"].Value}' does not exist; update or remove it")),
        Bad: [("AGENTS.md", "See `src/Does/Not/Exist.cs`.")],
        Good: [("AGENTS.md", "See `src/Cli/AGENTS.md` and `<tfm>`.")]),
];

Repo repository = new(
    p => Path.Exists(Path.Combine(repoRoot, p)),
    p => File.Exists(Path.Combine(repoRoot, p)) ? File.ReadAllText(Path.Combine(repoRoot, p)) : null);

int failures = 0;
foreach (Rule rule in rules)
{
    List<string> problems = [];
    foreach ((string file, string text) in rule.Bad)
    {
        if (!rule.Check(text, file, new Repo(_ => false, p => sampleFiles.GetValueOrDefault(p))).Any())
        {
            problems.Add($"self-test: expected a violation for bad sample {file}");
        }
    }

    foreach ((string file, string text) in rule.Good)
    {
        if (rule.Check(text, file, new Repo(_ => true, p => sampleFiles.GetValueOrDefault(p))).Any())
        {
            problems.Add($"self-test: expected no violation for good sample {file}");
        }
    }

    foreach (string file in ListFiles(rule.Pathspecs))
    {
        string text = File.ReadAllText(Path.Combine(repoRoot, file));
        foreach (Violation v in rule.Check(text, file, repository))
        {
            problems.Add($"{file}:{v.Line}: {v.Message}");
            if (githubActions)
            {
                Console.WriteLine($"::error file={file},line={v.Line}::{rule.Name}: {v.Message}");
            }
        }
    }

    Report(rule.Name, problems);
}

// Editors and agents often drop a UTF-8 byte order mark, which rewrites every line of the file.
if (baseRef is not null)
{
    string mergeBase = Git("merge-base", baseRef, "HEAD").Trim();
    List<string> problems = [];
    foreach (string file in Git("diff", "--name-only", "-z", "--diff-filter=M", mergeBase).Split('\0', StringSplitOptions.RemoveEmptyEntries))
    {
        string path = Path.Combine(repoRoot, file);
        if (File.Exists(path) && HasBom(GitBytes("cat-file", "blob", $"{mergeBase}:{file}")) && !HasBom(File.ReadAllBytes(path)))
        {
            problems.Add($"{file}: restore the UTF-8 BOM (EF BB BF) that this change removed");
        }
    }

    Report("Changed files keep an existing UTF-8 byte order mark", problems);
}

Console.WriteLine(failures == 0 ? "All repository conventions pass." : $"{failures} convention(s) failed.");
return failures == 0 ? 0 : 1;

void Report(string name, List<string> problems)
{
    Console.WriteLine($"{(problems.Count == 0 ? "PASS" : "FAIL")}  {name}");
    foreach (string problem in problems)
    {
        Console.WriteLine($"      {problem}");
    }

    failures += problems.Count == 0 ? 0 : 1;
}

IEnumerable<string> ListFiles(string[] pathspecs) =>
    Git(["ls-files", "-z", "--", .. pathspecs]).Split('\0', StringSplitOptions.RemoveEmptyEntries)
        .Where(f => File.Exists(Path.Combine(repoRoot, f)));

string Git(params string[] arguments) => Encoding.UTF8.GetString(GitBytes(arguments));

byte[] GitBytes(params string[] arguments)
{
    ProcessStartInfo startInfo = new("git") { RedirectStandardOutput = true, UseShellExecute = false };
    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }

    using Process process = Process.Start(startInfo)!;
    using MemoryStream output = new();
    process.StandardOutput.BaseStream.CopyTo(output);
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"git {string.Join(' ', arguments)} exited with {process.ExitCode}.");
    }

    return output.ToArray();
}

static bool HasBom(byte[] bytes) => bytes is [0xEF, 0xBB, 0xBF, ..];

static IEnumerable<(Match Match, int Line)> Find(string text, string pattern) =>
    Regex.Matches(text, pattern, RegexOptions.Multiline).Select(m => (m, text.AsSpan(0, m.Index).Count('\n') + 1));

static IEnumerable<Violation> CheckSkillFile(string text, string file)
{
    string[] parts = file.Split('/');
    if (parts.Length > 4 && parts[3] == "scripts" && Regex.IsMatch(file, @"\.(sh|bash|py)$"))
    {
        return [new(1, "skill scripts must be PowerShell or .NET file-based apps (.cs)")];
    }

    if (parts.Length != 4 || parts[3] != "SKILL.md")
    {
        return [];
    }

    Match frontmatter = Regex.Match(text, @"\A---\r?\n(?<yaml>[\s\S]*?)\r?\n---(\r?\n|$)");
    if (!frontmatter.Success)
    {
        return [new(1, "missing YAML frontmatter")];
    }

    YamlMappingNode? metadata;
    try
    {
        metadata = LoadYaml(frontmatter.Groups["yaml"].Value) as YamlMappingNode;
    }
    catch (YamlException ex)
    {
        return [new(1, $"frontmatter is not valid YAML: {ex.Message}")];
    }

    if (metadata is null)
    {
        return [new(1, "frontmatter must be a YAML mapping")];
    }

    List<Violation> problems = [];
    if (Get(metadata, "name") is not YamlScalarNode { Value: string name })
    {
        problems.Add(new(1, "frontmatter 'name' must be a string"));
    }
    else if (name != parts[2] || !Regex.IsMatch(name, "^[a-z0-9]([a-z0-9-]*[a-z0-9])?$") || name.Contains("--"))
    {
        problems.Add(new(1, $"name '{name}' must equal the folder name '{parts[2]}' and use lowercase letters, digits, and single hyphens"));
    }

    if (Get(metadata, "description") is not YamlScalarNode { Value: string description })
    {
        problems.Add(new(1, "frontmatter 'description' must be a string"));
    }
    else if (description.Trim().Length is 0 or > 1024)
    {
        problems.Add(new(1, $"description is {description.Trim().Length} characters; it must be 1-1024 and say what the skill does and when to use it"));
    }

    int lineCount = text.Split('\n').Length;
    if (lineCount > 500)
    {
        problems.Add(new(500, $"SKILL.md has {lineCount} lines (max 500); move detail into references/"));
    }

    problems.AddRange(Find(text, @"^#{1,6}\s+[Ww]hen to use\b")
        .Select(m => new Violation(m.Line, "put when-to-use guidance in the frontmatter description, not a body heading")));
    return problems;
}

static YamlNode? LoadYaml(string text)
{
    YamlStream stream = [];
    stream.Load(new StringReader(text));
    return stream.Documents.Count > 0 ? stream.Documents[0].RootNode : null;
}

static YamlNode? Get(YamlNode? node, string key) =>
    node is YamlMappingNode mapping
        ? mapping.Children.FirstOrDefault(entry => entry.Key is YamlScalarNode { Value: var k } && k == key).Value
        : null;

// The variable must apply to every dotnet process in the run: set it in the workflow-level env,
// or in the job-level env when the workflow has only one job.
static bool WorkflowSetsSessionId(YamlNode? workflow)
{
    return SetsIt(workflow)
        || Get(workflow, "jobs") is YamlMappingNode { Children.Count: 1 } jobs && SetsIt(jobs.Children.Single().Value);

    static bool SetsIt(YamlNode? scope) =>
        Get(Get(scope, "env"), SessionIdName) is YamlScalarNode { Value: GhaSessionId };
}

// Pipeline-level variables are either a mapping or a list of name/value entries.
static bool PipelineSetsSessionId(YamlNode? pipeline) => Get(pipeline, "variables") switch
{
    YamlMappingNode variables => Get(variables, SessionIdName) is YamlScalarNode { Value: AzdoSessionId },
    YamlSequenceNode variables => variables.Children.Any(v =>
        Get(v, "name") is YamlScalarNode { Value: SessionIdName } && Get(v, "value") is YamlScalarNode { Value: AzdoSessionId }),
    _ => false,
};

// Follows local template references, because entry pipelines often run dotnet only from templates.
bool RunsDotnet(string text, string file, Repo repo, HashSet<string> visited)
{
    if (runsDotnet.IsMatch(text))
    {
        return true;
    }

    foreach ((Match match, _) in Find(text, @"^[^#\n]*\btemplate:\s*['""]?(?<path>[^\s'""#]+)"))
    {
        string reference = match.Groups["path"].Value;
        if (reference.Contains("${{") || (reference.Contains('@') && !reference.EndsWith("@self", StringComparison.Ordinal)))
        {
            continue;
        }

        string path = ResolvePath(file, reference.Split('@')[0]);
        if (visited.Add(path) && repo.Read(path) is string template && RunsDotnet(template, path, repo, visited))
        {
            return true;
        }
    }

    return false;
}

static string ResolvePath(string fromFile, string reference)
{
    List<string> segments = reference.StartsWith('/') ? [] : [.. fromFile.Split('/')[..^1]];
    foreach (string segment in reference.Split('/', StringSplitOptions.RemoveEmptyEntries))
    {
        if (segment == "..")
        {
            if (segments.Count > 0)
            {
                segments.RemoveAt(segments.Count - 1);
            }
        }
        else if (segment != ".")
        {
            segments.Add(segment);
        }
    }

    return string.Join('/', segments);
}
record Violation(int Line, string Message);

record Repo(Func<string, bool> Exists, Func<string, string?> Read);

record Rule(
    string Name,
    string[] Pathspecs,
    Func<string, string, Repo, IEnumerable<Violation>> Check,
    (string File, string Text)[] Bad,
    (string File, string Text)[] Good);
