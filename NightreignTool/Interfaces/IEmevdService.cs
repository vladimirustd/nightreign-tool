// 

using NightreignTool.GameIds;
using static NightreignTool.GameIds.Emevd;

namespace NightreignTool.Interfaces;

public interface IEmevdService
{
    void ExecuteEmevdCommand(Emevd.EmevdCommand command);
}