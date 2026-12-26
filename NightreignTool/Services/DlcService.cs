// 

using System;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

public class DlcService(IMemoryService memoryService) : IDlcService
{
    
    public void CheckDlc()
    {
        var flags = memoryService.Read<nint>(CsDlcImp.Base) + CsDlcImp.ByteFlags;
        IsPreOrderGestureAvailable = memoryService.Read<byte>(flags + (int)CsDlcImp.Flags.PreOrderGestureCheck) == 1;
        IsDlcAvailable = memoryService.Read<byte>(flags + (int)CsDlcImp.Flags.DlcCheck) == 1;
    }

    public bool IsPreOrderGestureAvailable { get; private set; }
    public bool IsDlcAvailable { get; private set; }
}