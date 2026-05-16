using System;
using System.IO;
using Fork.ViewModel;

namespace Fork.Logic.CustomConsole;

public class ConsoleReader
{
    private readonly StreamWriter stdIn;

    public ConsoleReader(StreamWriter stdIn)
    {
        this.stdIn = stdIn;
    }

    public void Read(string line, EntityViewModel source)
    {
        try
        {
            stdIn.WriteLine(line);
        }
        catch (IOException)
        {
            // Process already exited — pipe is closed, nothing to send
        }
        ConsoleWriter.Write(line, source);
    }
}