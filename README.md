<div align="center">

# DiffRapid

**Fast, thorough compare and merge for Visual Studio 2026, with a matching command line and an MCP server for AI agents.**

[![Visual Studio Marketplace](https://img.shields.io/badge/Visual%20Studio%20Marketplace-DiffRapid-5C2D91?logo=visualstudio&logoColor=white)](https://marketplace.visualstudio.com/items?itemName=SureshSubramanian.DiffRapid)
[![Release](https://img.shields.io/github/v/release/isureshsubramanian/DiffRapid?include_prereleases&label=release)](https://github.com/isureshsubramanian/DiffRapid/releases)
[![CI](https://github.com/isureshsubramanian/DiffRapid/actions/workflows/ci.yml/badge.svg)](https://github.com/isureshsubramanian/DiffRapid/actions/workflows/ci.yml)
[![License: Apache 2.0](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)
![.NET](https://img.shields.io/badge/.NET-10%20%7C%20Standard%202.0-512BD4)
![Visual Studio](https://img.shields.io/badge/Visual%20Studio-2026-5C2D91)
![Tests](https://img.shields.io/badge/tests-1302%20passing-brightgreen)

**[Install from the Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=SureshSubramanian.DiffRapid)**

[Features](#features) ·
[Getting started](#getting-started) ·
[Command line](#command-line) ·
[AI and MCP](#ai-and-mcp) ·
[Quality](#quality-and-testing) ·
[Performance](#performance) ·
[Architecture](#architecture)

</div>

---

DiffRapid compares files, folders, documents, images, tables, binaries and .NET APIs without leaving the IDE.
It shows differences in the real Visual Studio editor, so syntax highlighting, IntelliSense and Go To Definition
keep working while you compare. The same engine powers the `diffrapid` command line and an MCP server that AI
agents can call.

> [!NOTE]
> Install DiffRapid from the
> [Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=SureshSubramanian.DiffRapid)
> and please report problems and ideas in [Issues](https://github.com/isureshsubramanian/DiffRapid/issues).

## Highlights

- **Editor-native text compare.** Side-by-side panes built on the Visual Studio editor, compared live as you type.
- **Three-way merge** with automatic resolution of safe conflicts, and conflict markers compatible with Git.
- **Folders at scale.** 200,000 files compared by size and date in about a second.
- **Beyond text.** Hex, image, CSV/TSV/Excel tables, Word/Excel/PowerPoint/PDF text, JSON/XML/YAML structure,
  C# members and the public API of assemblies and NuGet packages.
- **Change Map.** See what a branch or your uncommitted work changed, as a diagram of projects, packages and
  breaking API changes.
- **Local history.** Every save is kept, so you can compare with any earlier version, even outside source control.
- **AI that asks first.** Opt-in explanations and conflict proposals from a service you choose (OpenAI, Azure OpenAI,
  Ollama, LM Studio); secrets are masked and nothing changes until you accept it.
- **Agent-ready.** A read-only MCP server gives Claude Code, Copilot and other agents structured diffs.

## What's new in 1.2.0

- **Change Map:** click any summary card (projects, files, breaking changes, packages, other changes) to filter the diagram to what it counts and list the details, such as every changed file with its comparison; click it again to clear. Files outside any project, such as the README, are counted in **Other changes**.
- **Menu:** the DiffRapid commands in the Tools menu are now grouped under one **Tools > DiffRapid** submenu. Shortcuts you assigned to them keep working.
- **About:** **Tools > DiffRapid > About...** shows the version and build number (also linked from the Change Map), with a button that copies them for a bug report.
- **Patches:** applying a case-only rename patch a second time on Windows now says it is already applied.
- **Command line:** `diff -o <file>` writes the unified diff to the file (it was ignored without `--report`).
- **Git in other languages:** a file that does not exist at a revision is recognised when Git is set to a language
  other than English.
- **AI:** the "too many requests" message now says the API account may have no credit, and that API billing is
  separate from a ChatGPT or other chat subscription.

## What's new in 1.1.0

- **Change Map.** *Tools > DiffRapid > Change Map...* shows which projects, packages and public APIs changed between two
  Git revisions, or since your last commit (`diffrapid map` on the command line).
- **PDF compare.** PDFs open as text, page by page (`=== Page 2 ===`), in Visual Studio, the command line and MCP.
- **Archives and Git revisions as folder sides.** Compare a `.zip`, `.nupkg`, `.vsix`, `.jar` or `.war` with a folder, or a
  folder as it was at a revision (`C:\repo\src@HEAD~3`). They open read-only; the dialog has an **Archive…** picker.
- **Step through changed files.** **Previous** / **Next** buttons (or `F8` / `Shift+F8`) in the folder view, and
  matching buttons in an open file comparison that came from a folder.
- **Folder snapshots.** Save a folder's files, sizes, times and hashes, and later check what changed
  (**Save snapshot** / **Check snapshot**, `diffrapid snapshot`).
- **Word wrap** in file comparison and in the three-way merge, with both sides kept row-aligned.
- **Align lines.** Tell the comparison that line 40 on the left belongs with line 52 on the right, so it compares the
  stretches around them separately (`--align 40:52`).
- **Review comments and sessions.** Add notes to lines, see them in a **Comments** list and in HTML, Markdown and JSON
  reports (`--comment`), and **Save session** to reopen a comparison with its comments and alignment
  (*Tools > DiffRapid > Open Comparison Session...*). Recipes (`diffrapid run recipe.json`) script several commands.
- **View Patch.** Look at a patch's before and after without applying it: *Tools > DiffRapid > View Patch...*, the
  Solution Explorer right-click on a `.patch` or `.diff`, or `diffrapid patch-view`.
- **Smarter merge and noise filtering.** Auto-resolve now combines C# members added or edited by both sides
  (`diffrapid resolve --structural`), repeated renames are grouped as refactorings, and reformat-only changes are
  greyed out in more file types.

## Features

### Text compare

| | |
|---|---|
| **Views** | Side-by-side panes on the Visual Studio editor: syntax colours, line numbers, aligned gaps, synchronized scrolling, overview bar |
| **Algorithms** | Histogram (default), Myers, Minimal, Patience, None |
| **Ignore options** | Whitespace (changes or all), case, blank lines, line endings, numbers, a missing final line ending, regular-expression line filters and substitutions |
| **Detail** | Word- and character-level changes inside lines, moved-block detection |
| **Unimportant differences** | *Comments & formatting* greys out changes that do not affect the code (Roslyn for C#, comment syntax for other languages) |
| **Live** | Compares unsaved editor contents and re-compares 300 ms after each edit |
| **Wrap and align** | **Wrap** long lines with both sides kept row-aligned; **Align lines** pairs two lines that belong together |
| **Comments and sessions** | **Comment** adds a note to a line (listed under **Comments**, included in reports); **Save session** keeps the comparison, comments and alignment for later |
| **Actions** | Copy to left/right, save either side, create a patch, export an HTML or Markdown report |
| **Plugins** | Unpackers (zip archives, external programs) and prediffers (`PrettifyJson sort`, `PrettifyXml`, `JsonQuery`, `SortLines`, `IgnoreColumns`, ...) chained into a read-only comparison |
| **Entry points** | Compare Selected, Compare with Selected, Compare with Clipboard, Compare with Saved File, Compare with Earlier Version (Git and TFVC), Compare with Local History |

### Change Map

**Tools > DiffRapid > Change Map...** answers "what did this change do to the solution?" before you read it line by line.
It compares `HEAD` with your working tree; type any branch, tag or commit in **From** and **To** to compare those instead.

| | |
|---|---|
| **Summary** | Projects changed, files changed, breaking changes and packages |
| **Diagram** | Projects and changed packages with the references between them; added, changed and breaking are marked by colour and symbol. Drag cards to rearrange them (or `Ctrl`+arrow keys), zoom with `Ctrl`+mouse wheel |
| **List** | The same projects as a table, with breaking ones first |
| **API changes** | Pick a project to see its added, removed and changed public declarations; pick one to open the file comparison at that line |
| **Only near changes** | Hides projects that have no direct reference to or from a changed one |

The map is read from project files and C# source without building, so it opens quickly and works on code that does not
compile. The trade-off: inherited members and values computed by MSBuild are not seen, and the API changes cover C# only.

### Merge

- Three-way merge with Left, Base and Right panes and an editable Result.
- Take Left, Base, Right, Left + right or Right + left per conflict, or for all conflicts at once.
- **Auto-resolve** settles conflicts that are identical, whitespace-only or touch different lines, and in C# files also
  combines members and usings that each side added or edited.
- **Wrap** long lines across all three panes.
- **Propose** asks the configured AI service for a resolution; it is applied only through *Use proposal*.
- Git-style and diff3-style conflict markers.

### Folder compare

- Tree or flat view, with summary cards for changed, one-sided, renamed or moved, and identical files.
- Compare by full contents, quick contents, binary, xxHash64, date, date and size, size or existence.
- Rename and move detection, include and exclude masks, `.flt` filter files, time tolerance.
- **Previous** / **Next** buttons (or `F8` / `Shift+F8`) select the next changed file; `Enter` opens it.
- Either side can be an archive (`.zip`, `.nupkg`, `.vsix`, `.jar`, `.war`) or a Git revision of a folder
  (`folder@revision`, such as `src@HEAD~3`); these sides are read-only.
- **Save snapshot** records the right folder's files, sizes, times and hashes; **Check snapshot** reports what changed since.
- **Save session** reopens the same folder comparison later.
- Three-way folder compare, with conflicts opening a merge.
- **Synchronize** with mirror and update profiles, a preview of every operation, and deletes to the Recycle Bin.
- HTML and CSV reports, optionally with an embedded diff of every changed file.

### Specialized views

| View | What it does |
|---|---|
| **Hex** | Binary files byte by byte, with alignment of inserted and deleted bytes, 8/16/32 bytes per line |
| **Image** | Side by side, highlight, XOR, blend, swipe and subtract, with tolerance and offset |
| **Table** | CSV, TSV and Excel sheets matched by key columns (suggested automatically), numeric tolerance, ignored columns |
| **Office and PDF** | `.docx`, `.xlsx`, `.pptx` and `.pdf` compared as text, in read-only panes (PDFs page by page; scanned pages need an embedded text layer) |
| **Structure** | JSON, XML, YAML, MSBuild and `.resx` compared by keys; list items matched by `id`, `name` or `key` |
| **C# semantics** | Member-by-member comparison through Roslyn, ignoring usings, formatting, comments or regions |
| **.NET API** | Public API of `.dll`, `.exe`, `.winmd` and `.nupkg` files, with breaking changes marked |

### Patches and history

- **Apply Patch** previews every file, applies only the files you select, supports reverse and fuzz, and writes atomically.
- **View Patch** shows a patch's before and after without applying it (one file as a text comparison, several as a folder
  comparison): *Tools > DiffRapid > View Patch...*, or right-click a `.patch` / `.diff` in Solution Explorer.
- **Local history** keeps a copy of each saved file (configurable retention). Use *Compare with Local History*
  from the editor or Solution Explorer, or `diffrapid history` on the command line.

### Keyboard

| Shortcut | Command |
|---|---|
| `F8` / `Shift+F8` | Next / previous difference or conflict |
| `Ctrl+F8` / `Ctrl+Shift+F8` | Copy to right / copy to left (merge: take right / take left) |
| `Alt+Down` / `Alt+Up` | Next / previous difference |
| `Alt+Right` / `Alt+Left` | Copy to right / copy to left |

On a Mac keyboard (for example Windows in Parallels) the function keys may need `fn`, and `Alt` combinations may be
taken by the host; the toolbar buttons do the same as every shortcut.

Colours are customizable in **Tools > Options > Environment > Fonts and Colors** (items starting with "DiffRapid").
Behaviour is configured in **Tools > Options > DiffRapid** (File Comparison, Folder Comparison, Local History, AI).

## Getting started

### Install

Requires Visual Studio 2026 on Windows (x64 or ARM64). Visual Studio 2022 17.14 can install it too, but is not yet tested.

- **From Visual Studio:** open **Extensions > Manage Extensions**, search for **DiffRapid**, install it and restart
  Visual Studio.
- **From the Marketplace:** use the **Install** button on the
  [DiffRapid listing](https://marketplace.visualstudio.com/items?itemName=SureshSubramanian.DiffRapid).
- **Offline:** download `DiffRapid-<version>.vsix` from [Releases](https://github.com/isureshsubramanian/DiffRapid/releases)
  and double-click it.

### First comparison

1. Select two files in Solution Explorer, then right-click and choose **Compare Selected with DiffRapid**.
2. Or use **Tools > DiffRapid > Compare Files...**, **Compare Folders...** or **Merge Files...**.

### Build from source

Requirements:

- Windows 10 or 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Visual Studio 2026 with the **Visual Studio extension development** workload (for the extension)

```powershell
git clone https://github.com/isureshsubramanian/DiffRapid.git
cd DiffRapid

# Engine, command line and tests
dotnet build src/DiffRapid.Cli
dotnet test --project tests/DiffRapid.Core.Tests

# Visual Studio extension (needs Visual Studio's MSBuild)
msbuild src/DiffRapid.VisualStudio/DiffRapid.VisualStudio.csproj -restore
```

The extension package is written to `src/DiffRapid.VisualStudio/bin/<Configuration>/net472/DiffRapid.VisualStudio.vsix`.
Double-click it to install, or open `DiffRapid.slnx`, set `DiffRapid.VisualStudio` as the startup project and press
**F5** to run it in the experimental instance.

## Command line

`diffrapid` exposes the engine for scripts, CI and Git. Exit codes: `0` identical or merged cleanly,
`1` different or conflicts remain, `2` error. `patch` returns `1` when the patch is not empty, and `split-conflicts`
returns `1` when it split conflicts and `0` when the file has none.

```powershell
diffrapid diff left.cs right.cs --ignore-whitespace change     # unified diff
diffrapid diff left.cs right.cs --report html -o diff.html     # HTML, Markdown or JSON report
diffrapid merge base.txt mine.txt theirs.txt -o result.txt     # three-way merge
diffrapid dir src-old src-new --method hash --renames --json   # folder compare
diffrapid sync build-a build-b --profile mirror-right --dry-run
diffrapid table old.csv new.csv --key Id --tolerance 0.01
diffrapid struct appsettings.old.json appsettings.json
diffrapid semantic Old.cs New.cs --ignore usings,format
diffrapid api MyLib.1.0.0.nupkg MyLib.2.0.0.nupkg --breaking-only
diffrapid map main HEAD                                        # changed projects, packages and public APIs
diffrapid history list Program.cs
```

| Command | Purpose |
|---|---|
| `diff`, `patch`, `apply` | Text compare, unified diffs, applying patches (reverse, fuzz, dry run) |
| `merge`, `resolve`, `split-conflicts` | Three-way merge and conflict handling (`merge` compares lines exactly: it takes `--algorithm` and refuses the ignore and filter options) |
| `dir`, `dir3`, `sync` | Two- and three-way folder compare, synchronization |
| `hex`, `image`, `table`, `struct`, `semantic`, `api` | Specialized comparisons |
| `log`, `diff --rev` | Compare with Git or TFVC revisions |
| `map` | What changed between two Git revisions, or a revision and the working tree, by project: references, packages and public C# API (`--dir <repo>`, `--json`) |
| `history` | List, show, diff, snapshot and prune the local history |
| `snapshot` | Save a folder as a manifest (size, time, hash) and later compare the folder with it |
| `patch-view` | Show what a patch would change without applying it; `--export <folder>` writes the before and after trees |
| `run` | Run the commands of a JSON recipe, with variables and expected exit codes |
| `explain` | Ask an AI service to explain a diff or propose conflict resolutions |
| `plugins`, `info`, `git-config`, `mcp` | Utilities and setup |

Each command accepts only its own options: an unknown option, a value given to a switch, or a missing value is an
error (exit code `2`) that names the option, so a typo such as `--dryrun` never runs the command without it. `--`
ends the options, for file names that start with `-`. A separate value may not start with `--`; write
`--left-label=--text` instead. On Windows, slash-style switches such as `/ignorews:1`, `/ignorecase`,
`/ignoreblanklines`, `/ignoreeol`, `/o` and `/dl` are accepted; on macOS and Linux an argument starting with `/` is
always a path (use `-o`, `--ignore-case` and so on). Run `diffrapid --help` for every option.

Text that comes from files, repositories or AI services (file names, log entries, table cells, structured values,
AI replies) is printed with control characters such as ESC shown as `\xNN`, so it cannot drive the terminal. Diff
bodies and files written with `-o` are unchanged.

### Use with Git

```sh
diffrapid git-config --global    # prints the git config commands; review and run them in Git Bash
git difftool --tool=diffrapid
git mergetool --tool=diffrapid
```

The mergetool writes the merged file and returns `0` for a clean merge or `1` when conflicts remain.

## AI and MCP

### AI explanations and proposals

AI features are **off until you configure them** in **Tools > Options > DiffRapid > AI**.

- Works with any OpenAI-compatible endpoint (OpenAI, Ollama, LM Studio, ...) and Azure OpenAI.
- The API key is read from an environment variable and never stored in settings; local servers need none.
- Before the first request in a session, DiffRapid shows how much text will be sent and where.
- Passwords, keys, tokens, private keys and connection strings are masked before sending (on by default).
- **Explain** streams a summary of a diff; **Propose** suggests a resolution for a merge conflict.
  Thinking models show their progress, and nothing is applied until you choose *Use proposal*.

### MCP server for agents

`diffrapid-mcp` is a read-only [Model Context Protocol](https://modelcontextprotocol.io) server over stdio with
eight tools: `compare_files`, `compare_text`, `compare_folders`, `merge_three_way`, `compare_structure`,
`compare_api`, `semantic_diff` and `create_patch`.

```powershell
dotnet build src/DiffRapid.Mcp
claude mcp add diffrapid -- dotnet <repo>\src\DiffRapid.Mcp\bin\Debug\net10.0\diffrapid-mcp.dll --root C:\Work
```

The server reads only files inside its allowed root folders: each `--root <folder>`, or the directory the client
starts it in when none is given. A path outside
them, or a link that leads outside, is refused. `diffrapid mcp --root <folder>` prints a registration with the
roots filled in.

See [src/DiffRapid.Mcp/README.md](src/DiffRapid.Mcp/README.md) for Claude Code, Visual Studio Copilot and other clients.

## Quality and testing

| | |
|---|---|
| **Test suite** | 1,315 tests (xUnit v3 on Microsoft.Testing.Platform) covering diff algorithms, merge, folders, sync, patches, tables, images, hex, structure, semantics, API surfaces, change maps, reports, history, AI and MCP |
| **Continuous integration** | GitHub Actions builds and tests the engine and command line on Windows and Ubuntu, and builds the extension on Windows |
| **Safety** | Atomic writes for patches and sync, unsafe paths and links rejected, deletes to the Recycle Bin, AI requests tested without a network |
| **Analyzers** | Nullable reference types and Visual Studio threading analyzers across the solution |

```powershell
dotnet test --project tests/DiffRapid.Core.Tests
```

## Performance

Performance budgets are enforced by a dedicated harness, [`perf/DiffRapid.Perf`](perf/README.md). Each scenario runs
in a fresh process on deterministic, seeded input, and the harness also verifies the result counts.

| Scenario | Input | Budget | Measured |
|---|---|---:|---:|
| **T1** text | Two 200,000-line files (11.8 MB each), 50 scattered changed blocks | < 2 s, < 400 MB allocated | **0.36–0.49 s**, 205 MB |
| **T2** text, worst case | Same size, every line different | < 10 s, linear memory | **0.50 s**, 233 MB |
| **F1** folders | Two trees of 200,000 files in 20,000 folders, 1% changed, by size and date | < 15 s, < 1 GB managed | **1.0–1.4 s**, 76 MB peak |
| **Full** folders | The same trees, by full contents | reported | 12 s warm cache; slower on a cold disk |

Release build, .NET 10, Windows on ARM64 with four logical processors. Results depend on hardware and disk cache.

```powershell
dotnet build perf/DiffRapid.Perf -c Release
dotnet run --project perf/DiffRapid.Perf -c Release --no-build -- --runs 3
```

## Architecture

```
DiffRapid.Core          .NET Standard 2.0  compare, merge, folders, sync, patches, tables, images, hex, structure, history
DiffRapid.Documents     .NET Standard 2.0  Word, Excel, PowerPoint and PDF text extraction
DiffRapid.Semantic      .NET Standard 2.0  C# member-level comparison and the change map (Roslyn)
DiffRapid.Ai            .NET Standard 2.0  OpenAI-compatible and Azure OpenAI client, prompt builder, secret masking
DiffRapid.Cli           .NET 10            diffrapid command line
DiffRapid.Mcp           .NET 10            diffrapid-mcp server (ModelContextProtocol SDK)
DiffRapid.VisualStudio  .NET Framework 4.7.2  Visual Studio 2026 extension (VSIX)
```

The engine has no UI dependencies, so the extension, command line and MCP server share the same results.

| Path | Contents |
|---|---|
| `src/` | Engine, extension, command line, MCP server |
| `tests/DiffRapid.Core.Tests` | Test suite |
| `perf/DiffRapid.Perf` | Performance harness and budgets |
| `.github/workflows` | Continuous integration |

## Contributing

Contributions are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) first: DiffRapid is a clean-room
implementation, and contributions must not copy, port or translate source code from copyleft projects.

## From the maker of Agni

[Agni](https://github.com/isureshsubramanian/Agni) is a programming language for .NET that catches bugs your tests can
miss. It is new, and feedback is welcome.

## License

DiffRapid is licensed under the [Apache License 2.0](LICENSE). Third-party components and their licenses are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
