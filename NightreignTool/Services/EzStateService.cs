// 

using System;
using NightreignTool.Enums;
using NightreignTool.GameIds;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Utilities;
using static NightreignTool.GameIds.EzState;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

public class EzStateService(IMemoryService memoryService) : IEzStateService
{
    private bool _npcTalkCreated;

    public void ExecuteTalkCommand(EzState.TalkCommand command) => ExecuteTalkCommand(command, 0);

    public void ExecuteTalkCommand(EzState.TalkCommand command, long chrHandle)
    {
        var paramsLoc = memoryService.Game.Scratch<int>([..command.Params, 0]);

        var bytes = AsmLoader.GetAsmBytes(AsmScript.ExecuteTalkCommand);
        AsmHelper.WriteImmediateQword(bytes, chrHandle, 0x5A);
        AsmHelper.WriteAbsoluteAddresses(bytes, new[]
        {
            (Functions.ExternalEventTempCtor, 0x2A),
            (paramsLoc, 0x75),
            (Functions.ExecuteTalkCommand, 0xD5)
        });

        AsmHelper.WriteImmediateDwords(bytes, new[]
        {
            (command.CommandId, 0x24),
            (command.Params.Length, 0x67)
        });


        memoryService.Game.RunCode(bytes);
    }

    public EzState.EnvQueryResult EnvQuery(int commandId, params EzState.EnvQueryParam[] args)
    {
        if (!EnsureNpcTalkCreated()) return new EzState.EnvQueryResult();

        var paramCount = 1 + args.Length;

        var stackBase = CodeCaveOffsets.Base + CodeCaveOffsets.EnvParams;
        BuildStack(stackBase, commandId, args);

        var result = CodeCaveOffsets.Base + CodeCaveOffsets.EnvQueryResult;

        // no answer is no number: what lies there then is the answer to an earlier question
        return ExecuteEnvQuery(result, paramCount) ? ReadResult(result) : new EzState.EnvQueryResult();
    }


    public void RequestNewNpcTalk() => _npcTalkCreated = false;

    private bool EnsureNpcTalkCreated() => _npcTalkCreated = _npcTalkCreated || CreateNpcEzStateTalk(1000);

    private bool CreateNpcEzStateTalk(uint talkScriptId, uint blockId = 0, long chrHandle = 0)
    {
        var savedNpcTalk = CodeCaveOffsets.Base + CodeCaveOffsets.SavedNpcTalk;
        var bytes = AsmLoader.GetAsmBytes(AsmScript.CreateNpcTalk);
        AsmHelper.WriteAbsoluteAddresses(bytes, new[]
        {
            (savedNpcTalk, 0x6),
            ((nint)chrHandle, 0x23),
            (Functions.NpcEzStateTalkCtor, 0x59),
        });

        AsmHelper.WriteImmediateDwords(bytes, new[]
        {
            ((int)blockId, 0x12),
            ((int)talkScriptId, 0x1D),
        });

        return memoryService.Game.RunCode(bytes);
    }

    private void BuildStack(nint stackBase, int commandId, EzState.EnvQueryParam[] args)
    {
        memoryService.Write(stackBase, commandId);
        memoryService.Write(stackBase + 0x08, TypeInt);
        memoryService.Write(stackBase + 0x0C, 0);

        for (int i = 0; i < args.Length; i++)
        {
            var offset = (i + 1) * 0x10;
            var arg = args[i];

            switch (arg.TypeTag)
            {
                case TypeInt:
                    memoryService.Write(stackBase + offset, (int)arg.Value);
                    break;
                case TypeFloat:
                    memoryService.Write(stackBase + offset, (float)arg.Value);
                    break;
                case TypeObject:
                    memoryService.Write(stackBase + offset, (long)arg.Value);
                    break;
            }

            memoryService.Write(stackBase + offset + 0x08, arg.TypeTag);
            memoryService.Write(stackBase + offset + 0x0C, 0);
        }
    }

    private EzState.EnvQueryResult ReadResult(nint resultAddr)
    {
        var typeTag = memoryService.Read<int>(resultAddr + 0x08);

        return new EzState.EnvQueryResult
        {
            TypeTag = typeTag,
            IntValue = memoryService.Read<int>(resultAddr),
            FloatValue = memoryService.Read<float>(resultAddr),
            PtrValue = memoryService.Read<nint>(resultAddr)
        };
    }

    private bool ExecuteEnvQuery(nint result, int paramCount)
    {
        var bytes = AsmLoader.GetAsmBytes(AsmScript.ExecuteEnvQuery);
        var envParams = CodeCaveOffsets.Base + CodeCaveOffsets.EnvParams;
        var savedNpcTalk = CodeCaveOffsets.Base + CodeCaveOffsets.SavedNpcTalk;

        AsmHelper.WriteImmediateDwords(bytes, new[]
        {
            (paramCount, 0x7 + 2)
        });

        AsmHelper.WriteAbsoluteAddresses(bytes, new[]
        {
            (envParams, 0x10 + 2),
            (savedNpcTalk, 0x2A + 2),
            (result, 0x37 + 2),
            (Functions.EzStateEnvQueryImplCtor, 0x45 + 2)
        });

        return memoryService.Game.RunCode(bytes);
    }
}