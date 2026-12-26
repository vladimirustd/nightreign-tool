// 

using System;
using System.Collections.Generic;
using NightreignTool.Models;

namespace NightreignTool.Interfaces;

public interface IEventLogReader
{
    event Action<List<EventLogEntry>> EntriesReceived;
    void Start();
    void Stop();
}