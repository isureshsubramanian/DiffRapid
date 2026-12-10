using System.Threading.Tasks;

namespace DiffRapid.VisualStudio.UI;

/// <summary>
/// Lets a comparison that was opened from a folder comparison move on to the next or previous file that
/// differs in that folder comparison.
/// </summary>
internal interface IChangedFileStepper
{
    /// <summary>The path, relative to the folders, of the file this comparison shows.</summary>
    string CurrentPath { get; }

    /// <summary>True when another changed file exists in that direction (the list wraps, so this is false only when this is the only one).</summary>
    bool CanStep(int direction);

    /// <summary>Opens the comparison of the next (<paramref name="direction"/> &gt; 0) or previous changed file.</summary>
    Task StepAsync(int direction);

    /// <summary>Called once when the comparison the stepper was attached to closes, or was never opened as one, so the folder comparison can free what it kept for it.</summary>
    void Released();
}
