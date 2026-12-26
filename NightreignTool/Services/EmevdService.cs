// 

using NightreignTool.Enums;
using NightreignTool.GameIds;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Utilities;
using static NightreignTool.GameIds.Emevd;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

public class EmevdService(IMemoryService memoryService) : IEmevdService
{
    public void ExecuteEmevdCommand(Emevd.EmevdCommand command)
    {
        var data = new byte[command.ParamData.Length + 32];
        command.ParamData.CopyTo(data, 0);
        var args = memoryService.Game.Scratch(data);
        
        var bytes = AsmLoader.GetAsmBytes(AsmScript.ExecuteEmevdCommand);
        AsmHelper.WriteAbsoluteAddresses(bytes, new []
        {
            (Functions.EmkEventInsCtor, 0x67 + 2),
            (args, 0x95 + 2),
            (CSEmkSystem.Base, 0xA9 + 2),
            (Functions.EmevdSwitch, 0xC0 + 2)
        });
        
        AsmHelper.WriteImmediateDwords(bytes, new []
        {
            (command.GroupId, 0x7A + 2),
            (command.CommandId, 0x80 + 3)
        });
        memoryService.Game.RunCode(bytes);
    }
}