#!/usr/bin/env python3
# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

"""Generate isolated SDK projects, drive a build session and check observable results."""

import argparse
import csv
import hashlib
import json
import math
import os
from pathlib import Path
import statistics
import subprocess
import sys
import tempfile
import time


def project(root, name, references, executable=False):
    directory = root / name
    directory.mkdir()
    path = directory / (name + ".csproj")
    items = "".join(f'<ProjectReference Include="../{p}/{p}.csproj" />' for p in references)
    output = "<OutputType>Exe</OutputType>" if executable else ""
    path.write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{output}'
                    f'<TargetFramework>{tfm}</TargetFramework></PropertyGroup>'
                    f'<ItemGroup>{items}</ItemGroup></Project>')
    return path


class App:
    def __init__(self, root, count, files):
        self.root = root
        self.count = count
        names = [f"Library{i}" for i in range(count - 2)]
        if names:
            project(root, "Shared", [])
            for name in names:
                project(root, name, ["Shared"])
        self.entry = project(root, "App", names, True)
        self.source = root / ("Shared" if names else "App") / "Value.cs"
        self.output = self.entry.parent / "bin" / "Debug" / tfm
        self.edit(1)
        calls = []
        for i in range(files):
            directory = root / (names[i % len(names)] if names else "App")
            (directory / f"C{i}.cs").write_text(
                f"public static class C{i} {{ public static int F() => Value.Read() + Value.K; }}")
            if i < max(1, len(names)):
                calls.append(f"C{i}.F()")
        self.factor = len(calls)
        (self.entry.parent / "Program.cs").write_text("System.Console.WriteLine(" + "+".join(calls) + ");")

    def edit(self, value, constant=10, extra=""):
        self.expected = value + constant
        self.source.write_text(f"public static class Value {{ public const int K = {constant}; "
                               f"public static int Read() => {value}; {extra} }}\n")

    def verify(self):
        actual = subprocess.check_output(["dotnet", self.output / "App.dll"], text=True).strip()
        assert actual == str(self.expected * self.factor), (actual, self.expected, self.factor)

    def artifacts(self):
        paths = [p for p in self.root.glob("*/bin/Debug/**/*") if p.is_file()]
        paths.extend(self.root.glob("*/obj/Debug/*/ref/*.dll"))
        assert paths
        return {p: hashlib.sha256(p.read_bytes()).digest() for p in paths}

    def sdk(self, *options):
        subprocess.run(["dotnet", "build", self.entry, "--tl:off", "-v:q", *options],
                       cwd=self.entry.parent, check=True, stdout=sys.stderr)

    def parity(self):
        before = self.artifacts()
        self.sdk("-t:Rebuild")
        self.verify()
        after = self.artifacts()
        assert before == after, [str(p) for p in before.keys() | after.keys() if before.get(p) != after.get(p)]
        print(f"Matched {len(after)} artifacts against SDK Rebuild.", file=sys.stderr)


def request(process, mode, compilers=None, success=True):
    process.stdin.write("build\n")
    process.stdin.flush()
    line = process.stdout.readline()
    if not line:
        raise RuntimeError(f"Session terminated: {process.poll()}")
    result = json.loads(line)
    assert result["Mode"] == mode and (result["ExitCode"] == 0) == success, result
    if args.journal and success and mode != "fallback":
        assert result["Journal"], "Journal inactive; cannot attribute times to journal mode"
    if args.hosted and success and mode != "fallback":
        assert result["Hosted"], "Hosted task inactive; cannot attribute times to hosted mode"
    if compilers is not None:
        assert result["Compilers"] == compilers, result
    return result


def exercise(app, process):
    request(process, "planned")
    app.verify()
    request(process, "noop", 0)
    stamp = app.source.stat().st_mtime_ns
    app.edit(2)
    os.utime(app.source, ns=(stamp, stamp))
    request(process, "compile", 1)
    app.verify()
    app.source.touch()
    request(process, "noop", 0)
    app.edit(2, extra="public static int Unused() => 0;")
    request(process, "compile", app.count)
    app.verify()
    app.edit(2, 11, "public static int Unused() => 0;")
    request(process, "compile", app.count)
    app.verify()
    replacement = app.source.with_suffix(".tmp")
    replacement.write_text(app.source.read_text().replace("=> 2;", "=> 3;"))
    replacement.replace(app.source)
    app.expected += 1
    request(process, "compile", 1)
    app.verify()
    app.parity()
    (app.output / "Shared.dll").unlink()
    request(process, "planned")
    app.verify()
    app.source.write_text("not valid C#")
    request(process, "compile", 1, success=False)
    app.edit(3)
    request(process, "planned")
    app.verify()
    extra = app.entry.parent / "New File.cs"
    extra.write_text("class Added {}")
    request(process, "planned")
    extra.write_text("class Modified {}")
    request(process, "compile", 1)
    app.edit(4)
    request(process, "compile", 1)
    app.verify()
    extra.unlink()
    request(process, "planned")
    app.entry.write_text(app.entry.read_text().replace("<PropertyGroup>", "<PropertyGroup><Optimize>true</Optimize>"))
    request(process, "planned")
    app.edit(5)
    request(process, "compile", 1)
    app.verify()
    app.parity()
    nested = app.entry.parent / "Subfolder"
    nested.mkdir()
    (nested / "Other.cs").write_text("public class Other {}")
    request(process, "planned")
    (nested / "Other.cs").write_text("public class SomethingElse {}")
    request(process, "compile", 1)
    app.verify()
    props = app.root / "Directory.Build.props"
    props.write_text("<Project />")
    request(process, "fallback")
    props.unlink()
    marker = app.entry.parent / "executed.txt"
    app.entry.write_text(app.entry.read_text().replace("</Project>",
        '<Target Name="Custom" AfterTargets="Build"><WriteLinesToFile File="executed.txt" '
        'Lines="executed" /></Target></Project>'))
    request(process, "fallback")
    request(process, "fallback")
    assert marker.read_text().splitlines() == ["executed", "executed"]
    print("Correctness scenarios passed.", file=sys.stderr)


def measure(app, process, rounds, baseline):
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow(["projects", "round", "case", "wall_ms", "driver_ms", "compilers", "copies"])
    samples = {}

    def record(index, case, mode, compilers=None):
        start = time.perf_counter_ns()
        if baseline:
            app.sdk(*baseline)
            result = {}
        else:
            result = request(process, mode, compilers)
        elapsed = (time.perf_counter_ns() - start) / 1e6
        writer.writerow([app.count, index, case, round(elapsed, 3), result.get("Milliseconds"),
                         result.get("Compilers"), result.get("Copies")])
        sys.stdout.flush()
        if index > 0:
            samples.setdefault(case, []).append(elapsed)
        app.verify()

    record(-1, "initial", "planned")
    for i in range(rounds + 1):
        record(i, "noop", "noop", 0)
        app.edit(100 + i)
        record(i, "body", "compile", 1)
    for case, values in samples.items():
        print(f"{case}: n={len(values)} median={statistics.median(values):.2f} ms "
              f"p95={sorted(values)[math.ceil(.95 * len(values)) - 1]:.2f} ms", file=sys.stderr)
    app.parity()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("driver", type=Path)
    parser.add_argument("--projects", type=int, default=18)
    parser.add_argument("--files", type=int, default=800)
    parser.add_argument("--rounds", type=int, default=25)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--journal", action="store_true")
    parser.add_argument("--hosted", action="store_true")
    parser.add_argument("--baseline", choices=["default", "mt", "restore"])
    args = parser.parse_args()
    if args.projects != 1 and not 3 <= args.projects <= args.files + 2:
        parser.error("Choose 1 project or at least 3 with a file for every library.")
    if (args.files < 1 or args.rounds < 1 or (args.check and (args.baseline or args.projects == 1))
            or ((args.journal or args.hosted) and args.baseline)):
        parser.error("Positive file and round counts required; --check needs a multi-project driver run.")

    driver = args.driver.resolve()
    os.environ.update(DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_ADD_GLOBAL_TOOLS_TO_PATH="0", DOTNET_NOLOGO="1")
    with tempfile.TemporaryDirectory(prefix="build-lab-") as temp:
        root = Path(temp)
        version = subprocess.check_output(["dotnet", "--version"], cwd=root, text=True).strip()
        tfm = "net" + version.split(".")[0] + ".0"
        app = App(root, args.projects, args.files)
        if args.baseline:
            app.sdk()
            options = {"default": ["--no-restore"], "mt": ["-mt", "--no-restore"], "restore": ["-mt"]}
            measure(app, None, args.rounds, options[args.baseline])
        else:
            switches = ["--journal"] if args.journal else []
            if args.hosted:
                switches.append("--hosted")
            with subprocess.Popen(["dotnet", driver, app.entry, *switches], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  cwd=root, text=True) as proc:
                if args.check:
                    exercise(app, proc)
                else:
                    measure(app, proc, args.rounds, None)
                proc.stdin.close()
                assert proc.wait(timeout=15) == 0
