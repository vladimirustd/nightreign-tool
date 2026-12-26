// 

using System.Collections.Generic;
using NightreignTool.Models;

namespace NightreignTool.Interfaces;

public interface IAttackInfoService
{
    void ToggleAttackInfoHook(bool isEnabled);
    List<AttackInfo> PollAttackInfo();
}