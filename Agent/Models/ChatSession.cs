using System.IO.Pipes;

namespace Monitaris.Agent.Models;

public class ChatSession
{
    public int ProcessID { get; set; }
    public NamedPipeClientStream? PipeStream { get; set; }
}
