using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Threading;
using System.Threading.Tasks;
using DiffRapid.VisualStudio.Commands;
using Microsoft.VisualStudio.Workspace;

namespace DiffRapid.VisualStudio.Workspace;

// Open Folder (workspace) mode has its own Solution Explorer context menu, which the command table entries for
// solution items do not reach. Workspace file context actions are the supported way to add items to it.
internal static class OpenFolderIds
{
    public const string ProviderType = "6c1f9b52-7d0e-4a8c-9d3b-2f4e5a6b7c80";
    public const string ContextType = "b3a97e14-52c6-4f0d-8e21-9a4d1c7f3e65";
}

/// <summary>Gives every file one DiffRapid context, so the action provider below is asked about it.</summary>
[ExportFileContextProvider(OpenFolderIds.ProviderType, OpenFolderIds.ContextType)]
internal sealed class DiffRapidFileContextProviderFactory : IWorkspaceProviderFactory<IFileContextProvider>
{
    public IFileContextProvider CreateProvider(IWorkspace workspaceContext) => new Provider();

    private sealed class Provider : IFileContextProvider
    {
        public Task<IReadOnlyCollection<FileContext>> GetContextsForFileAsync(string filePath, CancellationToken cancellationToken)
        {
            var context = new FileContext(
                new Guid(OpenFolderIds.ProviderType),
                new Guid(OpenFolderIds.ContextType),
                filePath,
                new[] { filePath },
                "DiffRapid");
            return Task.FromResult<IReadOnlyCollection<FileContext>>(new[] { context });
        }
    }
}

/// <summary>The DiffRapid items of the Open Folder right-click menu on a file.</summary>
[ExportFileContextActionProvider(OpenFolderIds.ProviderType, OpenFolderIds.ContextType)]
internal sealed class DiffRapidActionProviderFactory : IWorkspaceProviderFactory<IFileContextActionProvider>
{
    public IFileContextActionProvider CreateProvider(IWorkspace workspaceContext) => new Provider();

    private sealed class Provider : IFileContextActionProvider
    {
        public Task<IReadOnlyList<IFileContextAction>> GetActionsAsync(string filePath, FileContext fileContext, CancellationToken cancellationToken)
        {
            var actions = new List<IFileContextAction>
            {
                Action(fileContext, "Compare with… (DiffRapid)", () => CompareCommands.CompareFromWorkspaceAsync(filePath)),
            };

            if (CompareCommands.IsPatchFilePath(filePath))
            {
                actions.Add(Action(fileContext, "View Patch (DiffRapid)", () => CompareCommands.ViewPatchFromWorkspaceAsync(filePath)));
                actions.Add(Action(fileContext, "Apply Patch (DiffRapid)…", () => CompareCommands.ApplyPatchFromWorkspaceAsync(filePath)));
            }

            return Task.FromResult<IReadOnlyList<IFileContextAction>>(actions);
        }

        private static IFileContextAction Action(FileContext context, string name, Func<Task> run) =>
            new FileContextActionCallback(
                context,
                async (progress, token) =>
                {
                    await run();
                    return new FileContextActionResult(true);
                },
                name);
    }
}
