# Incremental deployment microbenchmarks

From the checkout, set `work` to a private directory **outside** the checkout
on the filesystem to measure. Use the stock .NET 11 SDK, not the repo SDK.

```bash
micro="$PWD/benchmarks/IncrementalBuild/Micro"
cd "${work:?set work first}"
export DOTNET_CLI_HOME="$PWD/home" DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0
dotnet build "$micro" -c Release -p:ImportDirectoryBuildProps=false \
  -p:ImportDirectoryBuildTargets=false -p:ImportDirectoryPackagesProps=false \
  --source https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json
dotnet "$micro/bin/Release/net11.0/Micro.dll" --inProcess --filter '*' --job Dry
```

`Dry` checks execution only. Omit `--job Dry` for measurements; run separately
from other workloads. `--inProcess` avoids building generated projects under
the checkout's `global.json`. See `BenchmarkDotNet.Artifacts/results` in `work`.

One operation uses the benchmark's own Release DLL and portable PDB (sizes
logged during setup) and 1, 18, 200 or 1,000 prepopulated output directories.
[CopyOnly and HashOnly](Program.cs) isolate the [driver helpers](../Deployment.cs).
The baseline replaces both files per directory, then hashes the two sources
and every destination. Compare `CopyAndReuseSourceHashes` against that baseline
at **the same fanout**: ratio below 1 means lower mean elapsed time. It still
replaces every file but assigns the source digests to the copies. This assumes
a single writer and skips independent destination validation; final digests
are checked outside timing. These are warm filesystem costs, not compiler,
journal or end-to-end build times.
