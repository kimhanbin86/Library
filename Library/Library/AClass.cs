using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Library
{
    public delegate void LogMsgEventHandler(string call, string text);

    public abstract class AClass : IDisposable
    {
        #region 필드

        protected bool _LogEnabled = true;

        #endregion

        #region 속성

        public bool LogEnabled
        {
            get
            {
                return _LogEnabled;
            }
            set
            {
                _LogEnabled = value;
            }
        }

        #endregion

        #region 메서드

        protected virtual void LogWrite(string call, string text)
        {
            if (_LogEnabled)
            {
                // 통신 콜백 스레드가 로그를 남기는 중에 다른 스레드가 Dispose()하면 이벤트가 null이 될 수 있다.
                LogMsgEvent?.Invoke(call, text);
            }
        }

        public virtual void Dispose()
        {
            if (LogMsgEvent != null)
            {
                foreach (Delegate del in LogMsgEvent.GetInvocationList())
                {
                    LogMsgEvent -= (LogMsgEventHandler)del;
                }
            }
        }

        #endregion

        #region 이벤트

        public event LogMsgEventHandler LogMsgEvent;

        #endregion
    }
}
