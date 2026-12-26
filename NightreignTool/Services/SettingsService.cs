// 

using NightreignTool.Interfaces;
using NightreignTool.Memory;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

public class SettingsService(HookManager hookManager) : ISettingsService
{
    public void ToggleNoLogo(bool isEnabled) =>
        hookManager.SetCode(Patches.NoLogo, [0x90, 0x90], [0x74, 0x57], isEnabled);

    public void ToggleQuitMessage(bool isEnabled) =>
        hookManager.SetCode(Patches.NoQuitMessage, [0xE9, 0x1E, 0x01, 0x00, 0x00, 0x90],
            [0x0F, 0x85, 0x1D, 0x01, 0x00, 0x00], isEnabled);
    
}