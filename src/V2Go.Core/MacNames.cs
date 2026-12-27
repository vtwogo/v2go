using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace V2Go.Core;

/// <summary>
/// Looks names up through the name service of macOS, on one network card. An app may not talk to the router by itself: macOS asks the user first
/// ("Local Network"), and drops the packets until then. The system's own service needs no permission, and it knows the name server of each card.
/// </summary>
public static unsafe class MacNames
{
    const uint MoreComing = 1, Intermediates = 0x1000;

    sealed class Answer { public ushort Type; public List<byte[]> Records = []; public uint Ttl = 300; public bool Done, Failed; }

    /// <summary>Answers a DNS question as a name server would. Null if there was no answer in time.</summary>
    public static byte[]? Ask(byte[] question, string card, TimeSpan limit)
    {
        if (Read(question) is not var (name, type, end) || if_nametoindex(card) is not (> 0 and var index)) return null;
        var answer = new Answer { Type = type };
        var handle = GCHandle.Alloc(answer);
        nint service = 0;
        try
        {
            if (DNSServiceQueryRecord(out service, Intermediates, index, name, type, 1, &Receive, GCHandle.ToIntPtr(handle)) != 0) return null;
            for (var clock = Stopwatch.StartNew(); !answer.Done;)
            {
                var wait = new Poll { Fd = DNSServiceRefSockFD(service), Events = 1 };
                var left = (int)(limit - clock.Elapsed).TotalMilliseconds;
                if (left <= 0 || poll(&wait, 1, left) <= 0 || DNSServiceProcessResult(service) != 0) return null;
            }
        }
        finally
        {
            if (service != 0) DNSServiceRefDeallocate(service);
            handle.Free();
        }
        if (answer.Failed) return null;
        // The question again, then its records. Other names on the way (CNAME) are left out, as only the addresses matter.
        List<byte> reply = [question[0], question[1], 0x81, 0x80, 0, 1, 0, (byte)answer.Records.Count, 0, 0, 0, 0, .. question[12..end]];
        Span<byte> head = stackalloc byte[12];
        foreach (var record in answer.Records)
        {
            BinaryPrimitives.WriteUInt16BigEndian(head, 0xc00c); // the name in the question
            BinaryPrimitives.WriteUInt16BigEndian(head[2..], type);
            BinaryPrimitives.WriteUInt16BigEndian(head[4..], 1);
            BinaryPrimitives.WriteUInt32BigEndian(head[6..], answer.Ttl);
            BinaryPrimitives.WriteUInt16BigEndian(head[10..], (ushort)record.Length);
            reply.AddRange(head);
            reply.AddRange(record);
        }
        return [.. reply];
    }

    /// <summary>The name and type a DNS packet asks for, and where the question ends.</summary>
    static (string Name, ushort Type, int End)? Read(byte[] packet)
    {
        var name = new StringBuilder();
        var at = 12;
        while (at < packet.Length && packet[at] is > 0 and < 64 and var length && at + length < packet.Length)
        {
            foreach (var b in packet.AsSpan(at + 1, length)) name.Append(char.IsAsciiLetterOrDigit((char)b) || b is (byte)'-' or (byte)'_' ? ((char)b).ToString() : $"\\{b:000}");
            name.Append('.');
            at += length + 1;
        }
        return name.Length > 0 && at + 5 <= packet.Length && packet[at] == 0 ? (name.ToString(), BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(at + 1)), at + 5) : null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Receive(nint service, uint flags, uint card, int error, byte* name, ushort type, ushort kind, ushort length, byte* data, uint ttl, nint context)
    {
        var answer = (Answer)GCHandle.FromIntPtr(context).Target!;
        if (error is not (0 or -65538 or -65554)) { answer.Failed = answer.Done = true; return; } // those two: there is no such name or record
        if (error == 0 && type == answer.Type && answer.Records.Count < 30)
        {
            answer.Records.Add(new ReadOnlySpan<byte>(data, length).ToArray());
            answer.Ttl = Math.Min(answer.Ttl, ttl);
        }
        if ((flags & MoreComing) == 0 && (error != 0 || answer.Records.Count > 0)) answer.Done = true;
    }

    struct Poll { public int Fd; public short Events, Got; }

    [DllImport("libc")] static extern uint if_nametoindex(string name);
    [DllImport("libc")] static extern int poll(Poll* sockets, uint count, int milliseconds);
    [DllImport("libSystem")] static extern int DNSServiceQueryRecord(out nint service, uint flags, uint card, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ushort type, ushort kind,
        delegate* unmanaged[Cdecl]<nint, uint, uint, int, byte*, ushort, ushort, ushort, byte*, uint, nint, void> receive, nint context);
    [DllImport("libSystem")] static extern int DNSServiceRefSockFD(nint service);
    [DllImport("libSystem")] static extern int DNSServiceProcessResult(nint service);
    [DllImport("libSystem")] static extern void DNSServiceRefDeallocate(nint service);
}
