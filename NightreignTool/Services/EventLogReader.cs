// 

using System;
using System.Collections.Generic;
using System.Windows.Threading;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Models;

namespace NightreignTool.Services;

public class EventLogReader(IMemoryService memoryService) : IEventLogReader, IDisposable
{
    private DispatcherTimer _timer;
    private int _readIndex;
    
    private nint _writeIndexAddr;
    private nint _bufferAddr;
    
    public event Action<List<EventLogEntry>> EntriesReceived;
    
    public void Start()
    {
        Stop();
        _writeIndexAddr = CodeCaveOffsets.Base + CodeCaveOffsets.EventLogWriteIndex;
        _bufferAddr = CodeCaveOffsets.Base + CodeCaveOffsets.EventLogBuffer;
        _readIndex = memoryService.Read<int>(_writeIndexAddr) & 511; // what was written before is old
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += Poll;
        
        _timer.Start();
    }

    public void Stop() => _timer?.Stop();
    public void Dispose() => Stop();
    
    private void Poll(object sender, EventArgs e)
    {
        var writeIndex = memoryService.Read<int>(_writeIndexAddr) & 511;
        if (writeIndex == _readIndex) return;

        var entries = new List<EventLogEntry>();
        
        while (_readIndex != writeIndex)
        {
            var offset = _readIndex * 5;
            var eventId = memoryService.Read<uint>(_bufferAddr + offset);
            var value = memoryService.Read<byte>(_bufferAddr + offset + 4) != 0;
            entries.Add(new EventLogEntry(eventId, value));
            
            _readIndex = (_readIndex + 1) & 511;
        }

        EntriesReceived?.Invoke(entries);
    }
   
}