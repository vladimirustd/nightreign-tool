// 

using System.Collections.Generic;
using NightreignTool.Enums;
using NightreignTool.Models;

namespace NightreignTool.Interfaces;

public interface IParamRepository
{
    IReadOnlyList<Param> AvailableParams { get; }
    (int TableIndex, int SlotIndex) GetLocation(Param param);
    LoadedParam GetParam(Param param);
    Dictionary<Param, List<ParamEntry>> GetAllEntriesByParam();
    public Dictionary<string, Dictionary<uint, string>> LoadCustomNames();
    public void SaveCustomNames(Dictionary<string, Dictionary<uint, string>> customNames);

}