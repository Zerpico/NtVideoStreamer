using System;
using System.Text;
using BeetleX.Dispatchs;
using BeetleX.EventArgs;
using Microsoft.Extensions.Logging;

namespace BeetleX
{
    public interface ILogWriter
    {
        public void Add(LogItem e);
        public void Add(string removeIP, LogType type, string message);
    }

    public class LogWriterMicrosoft : ILogWriter
    {
        private SingleThreadDispatcher<LogItem> mDispatcher;

        private readonly ILogger _logger;
        public string Type { get; private set; }
        public LogWriterMicrosoft(string type, ILogger logger)
        {
            Type = type;
            _logger = logger;
            mDispatcher = new SingleThreadDispatcher<LogItem>(WriteLog);
        }
        public void Add(LogItem e)
        {
            mDispatcher.Enqueue(e);
        }

        public void Add(string removeIP, LogType type, string message)
        {
            Add(new LogItem(removeIP, type, message));
        }

        private void WriteLog( LogItem e)
        {
            _logger.Log(ConvertLog(e.Type), e.Message);
        }

        private LogLevel ConvertLog(LogType type)
        {
            return type switch
            {
                LogType.All => LogLevel.Trace,
                LogType.Trace => LogLevel.Trace,
                LogType.Debug => LogLevel.Debug,
                LogType.Info => LogLevel.Information,
                LogType.Warring => LogLevel.Warning,
                LogType.Error => LogLevel.Error,
                LogType.Fatal => LogLevel.Critical,
                LogType.Off => LogLevel.None,
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
            };
        }
    }

    public class LogItem
    {
        public LogItem(string removeIP, LogType type, string message)
        {
            RemoveIP = removeIP;
            Type = type;
            Message = message;
        }
        public string RemoveIP;
        public LogType Type;
        public string Message;
    }

    public class LogWriter : ILogWriter
    {
        public LogWriter(string type)
        {
            Type = type;
            mLogPath = System.IO.Directory.GetCurrentDirectory() +
                System.IO.Path.DirectorySeparatorChar + "logs" + System.IO.Path.DirectorySeparatorChar;
            if (!System.IO.Directory.Exists(mLogPath))
            {
                System.IO.Directory.CreateDirectory(mLogPath);
            }
            mDispatcher = new SingleThreadDispatcher<LogItem>(OnWriteLog);
        }

        public string Type { get; private set; }

        private string mLogPath;

        private int FileIndex = 0;

        private SingleThreadDispatcher<LogItem> mDispatcher;

        private System.IO.StreamWriter mWriter;

        private int mWriteCount;

        protected System.IO.StreamWriter GetWriter()
        {
            if (mWriter == null || mWriter.BaseStream.Length > 1024 * 1024 * 20)
            {
                if (mWriter != null)
                {
                    mWriter.Flush();
                    mWriter.Close();
                }
                string filename;
                do
                {
                    filename = mLogPath + Type + "_" + DateTime.Now.ToString("yyyyMMdd") + "_" + ++FileIndex + ".txt";
                } while (System.IO.File.Exists(filename));
                mWriter = new System.IO.StreamWriter(filename, false, Encoding.UTF8);

            }
            return mWriter;

        }

        private void OnWriteLog(LogItem e)
        {
            mWriteCount++;
            System.IO.StreamWriter writer = GetWriter();
            writer.Write(DateTime.Now);
            writer.Write("\t");
            writer.Write(e.Type.ToString());
            writer.Write("\t");
            writer.Write(e.RemoveIP != null ? e.RemoveIP : "SYSTEM");
            writer.Write("\t");
            writer.WriteLine(e.Message);
            if (mWriteCount > 200 || mDispatcher.Count == 0)
            {
                writer.Flush();
                mWriteCount = 0;
            }
        }

        public void Add(string removeIP, LogType type, string message)
        {
            Add(new LogItem(removeIP, type, message));
        }

        public void Add(LogItem e)
        {
            mDispatcher.Enqueue(e);
        }

        public void Run()
        {

        }
    }
}
