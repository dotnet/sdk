# Worked examples

One small solution, followed through both build prototypes. The commands,
output and numbers are from real runs on SDK 11.0.101, with long paths
shortened to `/repo`. For how the code is organized, read the
[architecture](ARCHITECTURE.md).

Timings here come from single runs on a shared machine. They show where time
goes, not how fast the tools are. For that, read the
[results](results/README.md).

- [1. A first build](#1-a-first-build): the SDK sees 3 projects instead of 4
- [2. Building again](#2-building-again): what is reused after each change
- [3. CI](#3-ci): a new folder, commit and run number
- [4. Saying no](#4-saying-no): when it hands over to `dotnet build`
- [5. Editing code](#5-editing-code): what FastBuild recompiles

## The solution

```text
App ──> Orders  ──> Money
    └─> Billing ──> Money
```

`Money` has a price, `Orders` and `Billing` each compute a total from it, and
`App` prints the sum. The project files contain nothing unusual. This is all
of `Billing.csproj`, and `Orders.csproj` is identical:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Money/Money.csproj" />
  </ItemGroup>
</Project>
```

## 1. A first build

**Group the projects.** `Orders` and `Billing` have the same settings and the
same kind of reference, so they share a shape. The SDK needs to see one of
them, not both.

| Shape | Real projects | Why it's separate |
| --- | --- | --- |
| `Shape000x` | Money | A library with no references |
| `Shape001x` | Orders, Billing | A library that references a `Shape000x` |
| `Shape002x` | App | A program that references a `Shape001x` |

**Ask the SDK.** The tool writes three nearly empty projects with those names
and runs `dotnet build` on them. It records the compiler command the SDK
chose for each. The one for `Shape001x` has 214 lines. These are the only
ones that mention a project:

```text
/reference:/repo/.shapes/Shape000x/obj/Debug/net11.0/ref/Shape000x.dll
/out:obj/Debug/net11.0/Shape001x.dll
/refout:obj/Debug/net11.0/refint/Shape001x.dll
/analyzerconfig:obj/Debug/net11.0/Shape001x.GeneratedMSBuildEditorConfig.editorconfig
ShapeSource.cs
obj/Debug/net11.0/Shape001x.AssemblyInfo.cs
```

**Fill in the real names.** For `Billing`, `Shape001x` becomes `Billing`,
`Shape000x` becomes `Money`, and the placeholder source becomes the real one:

```text
/reference:/repo/Money/obj/Debug/net11.0/ref/Money.dll
/out:obj/Debug/net11.0/Billing.dll
/refout:obj/Debug/net11.0/refint/Billing.dll
/analyzerconfig:obj/Debug/net11.0/Billing.GeneratedMSBuildEditorConfig.editorconfig
Invoice.cs
obj/Debug/net11.0/Billing.AssemblyInfo.cs
```

Those are the lines the SDK itself uses for `Billing`. The other 208 are the
same for both.

Replacing names isn't quite enough. The SDK sorts references by file name, so
`Money.dll` belongs two lines earlier than `Shape000x.dll` did. The tool
sorts them again. Getting details like this right is why we compare
[every output file](decisions/020-build-shapes.md) with an ordinary build.

**Compile.** All four projects compile in one process: `Money`, then `Orders`
and `Billing` together, then `App`.

```text
shapes: 4 projects, 3 shapes, graph 50, sdk 7261, verify 116, derive 17, compile 3114
```

The numbers are milliseconds. Asking the SDK took most of the time, and
filling in four real projects took 17 ms. A 100-project version of this
solution would still have three shapes, so the SDK would do no more work.

## 2. Building again

With a folder for saved answers, the second build doesn't need the SDK. Each
build below starts by deleting every `bin` and `obj` folder.

| Change since the last build | Does the SDK run? | Why |
| --- | --- | --- |
| Nothing | No, `reuse 124` | Every input is the same |
| Price in `Money/Price.cs` | No, `reuse 93` | Source code doesn't change how to build |
| New `Shipping` project, like `Billing` | No, `reuse 89` | Its shape is already known |
| `<Nullable>enable</Nullable>` for all projects | **Yes**, `sdk 4694` | The SDK might decide something different |

**The changed price shows up in the output straight away.** Source code isn't
part of a shape, so `Money` is compiled again even though the SDK's answers are
reused. Projects that didn't change can be
[reused too](ARCHITECTURE.md#what-is-a-shape).

## 3. CI

A CI run usually has a new folder, a new commit and a new run number. Here
is the same solution, committed to Git, with saved answers shared by two
runs:

| | Run 41 | Run 42 |
| --- | --- | --- |
| Folder | `/runner/shop` | `/agent2/shop` |
| Commit | `08895fb` | `f6a17e5` |
| SDK | `sdk 2312` | `reuse 54` |
| Version in `App.dll` | `1.0.0+08895fb…` | `1.0.0+f6a17e5…` |

The folder and commit appear in the saved answers, so the tool replaces them.
The run number doesn't matter because **no project read it**.

Now make it matter:

```xml
<Version>1.0.$(GITHUB_RUN_NUMBER)</Version>
```

| Build | SDK | Version |
| --- | --- | --- |
| Run 42 | `sdk 2592`: the settings changed | `1.0.42` |
| Run 42 again | `reuse 48` | `1.0.42` |
| Run 43 | `sdk 2414`: a value the build read has changed | `1.0.43` |

MSBuild reports which environment variables it reads. That's how the tool
knows run 43 needs a new answer but run 42 of the original project didn't.
[More on CI](decisions/022-portable-shapes.md)

## 4. Saying no

This shared setting applies to just one project:

```xml
<PropertyGroup Condition="'$(MSBuildProjectName)' == 'Orders'">
  <Nullable>enable</Nullable>
</PropertyGroup>
```

`Orders` and `Billing` still look identical, but no longer build the same
way. A stand-in called `Shape001x` would get the wrong answer for `Orders`.
The tool doesn't try:

```text
shapes: using dotnet build because /repo/Directory.Build.props can treat projects differently
Build succeeded.
```

The build is correct, just not faster.

## 5. Editing code

FastBuild is a separate tool for repeated edits. It stays running and
remembers one full SDK build. This session uses the same solution, now with
`Shipping`:

```text
$ dotnet fastbuild dev App/App.csproj --run
```

| Step | Result | Projects compiled |
| --- | --- | ---: |
| Start | SDK build, 2,954 ms | All 5 |
| Rebuild with no changes | 3.4 ms | 0 |
| Change `n * 20` to `n * 30` in `Money` | 60.9 ms | 1 |
| Add a public method to `Money` | 114.5 ms | 5 |
| Add a file, `Orders/Extra.cs` | SDK build, 1,717 ms | All 5 |

**Changing a method body compiles one project.** The other four only depend
on what `Money` makes public, and that hasn't changed. Their copies of
`Money.dll` are updated and the app prints 180 instead of 120.

**Adding a public method compiles all five.** Nothing uses the new method, so
this is wasted work. Avoiding it is one of our [targets](EXECUTIVE.md).

**Adding a file goes back to the SDK.** The remembered plan lists exact
source files, so FastBuild makes a new plan instead of guessing.

## Try it

- Build shapes: [reproduction steps](README.md)
- FastBuild: [install it on your own app](README.md#try-fastbuild-on-your-app)
