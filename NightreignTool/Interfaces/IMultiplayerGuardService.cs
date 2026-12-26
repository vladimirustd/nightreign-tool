namespace NightreignTool.Interfaces;

/// <summary>Stands between a function and a run with other players in it.</summary>
public interface IMultiplayerGuardService
{
    /// <summary>May go on without a question.</summary>
    bool CanEnableCheats { get; }

    /// <summary>May go on; asks the user when others are in the run.</summary>
    bool TryToEnableCheats();

    void RefreshSession();
}
