# DiffRapid

**Fast, thorough compare and merge without leaving Visual Studio.**

DiffRapid shows differences in the real Visual Studio editor, so syntax highlighting, IntelliSense and
Go To Definition keep working while you compare. It re-compares as you type and handles large files and
folders quickly: a 10 MB file pair in under half a second, 200,000 files in about a second.

> Please report problems and ideas on
> [GitHub](https://github.com/isureshsubramanian/DiffRapid/issues).

## What's new in 1.1.1

- **Change Map:** click any summary card (projects, files, breaking changes, packages, other changes) to filter the diagram to what it counts and list the details, such as every changed file with its comparison; click it again to clear. Files outside any project, such as the README, are counted in **Other changes**.
- **Menu:** the DiffRapid commands in the Tools menu are now grouped under one **Tools > DiffRapid** submenu. Shortcuts you assigned to them keep working.
- **About:** **Tools > DiffRapid > About...** shows the version and build number, with a button that copies them for a bug report.
- **Fixes:** re-applying a case-only rename patch, `diff -o` on the command line, Git set to a language other than
  English, and a clearer message when an AI service reports no credit.

## What's new in 1.1.0

- **Change Map:** a diagram of which projects, packages and public APIs changed on your branch.
- **PDF compare:** PDFs open as text, page by page.
- **Archives and Git revisions as folder sides:** compare a `.zip`, `.nupkg` or `.vsix` with a folder, or a folder as it
  was at a revision such as `src@HEAD~3` (read-only).
- **Step through changed files** with Previous / Next buttons in the folder view and in an open file comparison.
- **Folder snapshots:** save a folder's sizes, times and hashes and later check what changed.
- **Word wrap** in file comparison and three-way merge, **Align lines** to pair lines that belong together, and
  **review comments** that appear in reports.
- **Sessions:** save a comparison with its comments and alignment, and reopen it from the Tools menu.
- **View Patch:** see what a patch would change without applying it.
- **Smarter merge:** Auto-resolve combines C# members that both sides added or edited.

## See the whole change at a glance

**Tools > DiffRapid > Change Map...** shows what your uncommitted work, or any branch or commit, did to the solution:

- **Summary figures:** projects changed, files changed, breaking changes and packages.
- **A diagram you can arrange:** projects and changed packages with their references; drag the cards where you want them.
- **Public API changes:** what was added, removed or changed in each project, with breaking changes marked.
- **One click to the code:** pick a change to open the comparison at that line.

It reads project files and C# source without building, so it opens quickly (inherited members are not detected).

## Compare anything

| | |
|---|---|
| **Text** | Side-by-side panes with inline word and character changes, moved blocks, an overview bar, and ignore options for whitespace, case, blank lines, line endings, numbers and regular expressions |
| **Merge** | Three-way merge with an editable result, per-conflict choices and Auto-resolve for safe conflicts |
| **Folders** | Tree view with summary cards, rename and move detection, filters, archives and Git revisions as sides, snapshots, three-way folders, synchronization and HTML/CSV reports |
| **Hex** | Binary files byte by byte, with alignment of inserted and deleted bytes |
| **Images** | Side by side, highlight, XOR, blend, swipe and subtract |
| **Tables** | CSV, TSV and Excel sheets matched by key columns, with numeric tolerance |
| **Documents** | Word, Excel, PowerPoint and PDF compared as text |
| **Structure** | JSON, XML, YAML, MSBuild and .resx compared by keys, ignoring formatting and order |
| **C# and .NET** | Member-by-member C# comparison through Roslyn, and the public API of assemblies and NuGet packages with breaking changes marked |

## Built for daily work

- **Compare from anywhere:** two files in Solution Explorer, a file with the clipboard, with its saved version,
  with an earlier Git or TFVC version, or with its local history.
- **Local history:** every save is kept, so you can go back even outside source control.
- **Plugins:** unpack archives and normalize text (sort JSON keys, sort lines, select JSON paths) before comparing.
- **Patches and reports:** create and apply patches with a preview, export comparisons to HTML or Markdown.
- **Keyboard:** F8 / Shift+F8 for the next and previous difference, Ctrl+F8 / Ctrl+Shift+F8 to copy across. Every
  shortcut also has a toolbar button.

## AI, only when you ask

Explain a diff or get a proposal for a merge conflict from an AI service you configure: OpenAI, Azure OpenAI,
or a local model through Ollama or LM Studio. It is off until you set it up in
**Tools > Options > DiffRapid > AI**, asks before the first request, masks passwords, keys and connection strings,
and never changes your files: proposals are applied only when you choose *Use proposal*.

## Getting started

1. Select two files in Solution Explorer, right-click and choose **Compare Selected with DiffRapid**.
2. Or use **Tools > DiffRapid > Compare Files...**, **Compare Folders...** or **Merge Files...**.
   In a Git repository, try **Change Map...** to see what you have changed.
3. Adjust behaviour in **Tools > Options > DiffRapid** and colours in
   **Tools > Options > Environment > Fonts and Colors** (items starting with "DiffRapid").

DiffRapid also ships a command line (`diffrapid`) and an MCP server for AI agents; see the
[repository](https://github.com/isureshsubramanian/DiffRapid) for both.

Free and open source under the [Apache License 2.0](https://github.com/isureshsubramanian/DiffRapid/blob/main/LICENSE).
