using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Library.Log
{
    public struct Msg
    {
        public string date;
        public string time;

        public string call;
        public string text;

        public string file;
    }

    public delegate void MsgEventHandler(Msg msg);

    public sealed class Log
    {
        public static bool Enabled = true;

        /// <summary>
        /// 남은 로그를 모두 쓰고 로그를 끝낸다(최대 5초). 프로그램을 종료할 때 한 번만 호출한다.
        /// 호출한 뒤에 남긴 로그는 파일에 저장되지 않는다.
        /// </summary>
        public static void Dispose()
        {
            if (MsgEvent != null)
            {
                foreach (Delegate del in MsgEvent.GetInvocationList())
                {
                    MsgEvent -= (MsgEventHandler)del;
                }
            }

            // 로그 스레드는 남은 로그를 모두 쓰고 종료한다.
            Instance._isRunning = false;

            // 로그를 쓸 수 없는 상태여도 프로그램이 종료되도록 최대 5초만 기다린다.
            Stopwatch stopwatch = Stopwatch.StartNew();

            while (Instance._thread.IsAlive && stopwatch.ElapsedMilliseconds < 5000)
            {
                Application.DoEvents();

                Thread.Sleep(1);
            }
        }

        public static void Write(string call, string text, string file = "", bool isView = true)
        {
            Msg msg = CreateMsg(call, text, file);

            if (Enabled)
            {
                Instance._queue.Enqueue(msg);
            }

            if (isView)
            {
                MsgEvent?.Invoke(msg);
            }
        }

        private static Msg CreateMsg(string call, string text, string file)
        {
            DateTime now = DateTime.Now;

            Msg msg = new Msg();

            msg.date = now.ToString("yyyy-MM-dd");
            msg.time = now.ToString("HH:mm:ss.fff");

            msg.call = call;
            msg.text = text;

            msg.file = file;

            return msg;
        }

        public static event MsgEventHandler MsgEvent;

        #region singleton

        private static readonly Lazy<Log> s_instance = new Lazy<Log>(() => new Log());
        private static Log Instance { get { return s_instance.Value; } }

        private Log()
        {
            _thread = new Thread(Process);
            _thread.IsBackground = true;
            _isRunning = true;
            _thread.Start();
        }

        #region Thread

        private Thread _thread = null;
        private bool _isRunning = false;
        private void Process()
        {
            while (_isRunning)
            {
                WriteQueue();

                Thread.Sleep(1);
            }

            // Dispose()를 호출할 때까지 쌓인 로그
            WriteQueue();
        }
        private void WriteQueue()
        {
            while (_queue.TryDequeue(out Msg msg))
            {
                Write(msg);
            }
        }

        #endregion

        #region 필드

        private ConcurrentQueue<Msg> _queue = new ConcurrentQueue<Msg>();

        private bool _isWriteFailed = false;

        #endregion

        #region 메서드

        private string GetPath(Msg msg)
        {
            string s1 = msg.date.Substring(0, 4); // yyyy
            string s2 = msg.date.Substring(5, 2); // MM
            string s3 = msg.date.Substring(8, 2); // dd
            string s4 = msg.time.Substring(0, 2); // HH

            // ..\\Log\\yyyy\\MM\\dd
            string path = string.Format("{0}\\Log\\{1}\\{2}\\{3}", Application.StartupPath, s1, s2, s3);
            if (Directory.Exists(path) == false)
            {
                Directory.CreateDirectory(path);
            }

            string result;
            if (msg.file == "")
            {
                // ..\\HH.log
                result = string.Format("{0}\\{1}.log", path, s4);
            }
            else
            {
                // ..\\HH_file.log
                result = string.Format("{0}\\{1}_{2}.log", path, s4, msg.file);
            }

            return result;
        }

        private void Write(Msg msg)
        {
            try
            {
                using (FileStream fileStream = new FileStream(GetPath(msg), FileMode.Append))
                {
                    using (StreamWriter streamWriter = new StreamWriter(fileStream))
                    {
                        string value = string.Format("{0}\t{1}\t{2}\t{3}", msg.date, msg.time, msg.call, msg.text);

                        streamWriter.WriteLine(value);
                    }
                }

                _isWriteFailed = false;
            }
            catch (Exception ex)
            {
                // 실패 내용을 큐에 다시 넣으면 그 로그도 실패해 끝없이 늘어난다.
                // 실패가 시작될 때 한 번만 화면에 알리고, 다시 성공하면 초기화한다.
                if (_isWriteFailed == false)
                {
                    _isWriteFailed = true;

                    MsgEvent?.Invoke(CreateMsg("Library.Log::Write", ex.ToString(), ""));
                }
            }
        }

        #endregion

        #endregion
    }
}
