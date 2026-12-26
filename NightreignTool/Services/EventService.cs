using System;
using System.Collections.Generic;
using System.Linq;
using NightreignTool.Enums;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Utilities;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services
{
    public class EventService(IMemoryService memoryService, HookManager hookManager) : IEventService
    {
        
        public void SetEvent(long eventId, bool flagValue) =>
            memoryService.Game.Call(Functions.SetEvent, memoryService.Read<nint>(VirtualMemFlag.Base), eventId, flagValue);

        public void SetEvents(IEnumerable<long> eventIds, bool flagValue)
        {
            foreach (var eventId in eventIds)
                SetEvent(eventId, flagValue);
        }

        public bool GetEvent(long flagId) =>
            memoryService.Game.Call(Functions.GetEvent, out var on, memoryService.Read<nint>(VirtualMemFlag.Base), flagId) &&
            (on & 0xFF) == 1;

        public void PatchEventEnable()
        {
            hookManager.SetCode(Patches.CanDrawEvents1, [0xB0, 0x01], [0x32, 0xC0], true);
            hookManager.SetCode(Patches.CanDrawEvents2, [0xB0, 0x01], [0x32, 0xC0], true);
        }

        public void ToggleDrawEvents(bool isEnabled)
        {
            var ptr = memoryService.Read<nint>(CSDbgEvent.Base) + CSDbgEvent.DrawEvent;
            memoryService.Write(ptr, isEnabled);
        }

        public void ToggleDisableEvents(bool isEnabled)
        {
            var ptr = memoryService.Read<nint>(CSDbgEvent.Base) + CSDbgEvent.DisableEvent;
            memoryService.Write(ptr, isEnabled);
        }

        public bool AreAllEventsTrue(long[] eventToCheck) => eventToCheck.All(GetEvent);
        
        public void ToggleEvent(long eventId) => SetEvent(eventId, !GetEvent(eventId));

        public void ToggleEvents(IEnumerable<long> eventIds)
        {
            foreach (var eventId in eventIds)
                ToggleEvent(eventId);
        }
        
        public void ToggleEventLogger(bool isEnabled)
        {
            var code = CodeCaveOffsets.Base + CodeCaveOffsets.EventLogCode;
            if (isEnabled)
            {
                var bytes = AsmLoader.GetAsmBytes(AsmScript.EventLogHook);
                var writeIndex = CodeCaveOffsets.Base + CodeCaveOffsets.EventLogWriteIndex;
                var buffer = CodeCaveOffsets.Base + CodeCaveOffsets.EventLogBuffer;
                var hookLoc = Functions.SetEvent;
                
                AsmHelper.WriteRelativeOffsets(bytes, [
                (code + 0x8, writeIndex, 6, 0x8 + 2),
                (code + 0x13, buffer, 7, 0x13 + 3),
                (code + 0x2B, writeIndex, 6, 0x2B + 2),
                (code + 0x34, hookLoc + 0x5, 5, 0x34 + 1)
                ]);
                
                memoryService.WriteBytes(code, bytes);
                hookManager.InstallHook(code, hookLoc, [0x48, 0x89, 0x5C, 0x24, 0x08]);
            }
            else
            {
                hookManager.UninstallHook(code);
            }
        }
    }
}