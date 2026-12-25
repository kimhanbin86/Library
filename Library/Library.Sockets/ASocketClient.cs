using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;

namespace Library.Sockets
{
    public abstract class ASocketClient : ADevice
    {
        #region 필드

        protected Socket _Client = null;

        protected string _IP = "127.0.0.1";
        protected int _Port = 5200;
        protected int _ConnectTimeout = 1000;

        protected int _ReceiveTimeout = 1000;
        protected int _ReceiveBufferSize = 8192;
        protected byte[] _ReceiveBuffer = null;

        protected int _SendTimeout = 1000;
        protected int _SendBufferSize = 8192;

        protected ProtocolType _ClientType = ProtocolType.Tcp;
        protected IPEndPoint _ServerEP = null;

        private int _keepAliveTime = 0;

        // _Client와 _connectResult는 _connectLock을 잡고 함께 바꾼다.
        // lock 안에서는 이벤트, 로그, 대기를 호출하지 않는다.
        private readonly object _connectLock = new object();
        private IAsyncResult _connectResult = null;

        #endregion

        #region 속성

        public bool IsConnected
        {
            get
            {
                // 확인하는 동안 다른 스레드가 연결을 끊을 수 있으므로 한 번만 읽어서 사용한다.
                Socket client = _Client;

                if (client != null)
                {
                    if (client.Connected)
                    {
                        return client.IsConnected();
                    }
                }
                return false;
            }
        }

        public string IP
        {
            get
            {
                return _IP;
            }
            set
            {
                _IP = value;
            }
        }
        public int Port
        {
            get
            {
                return _Port;
            }
            set
            {
                _Port = value;
            }
        }

        /// <summary>
        /// Connect()가 기다리는 시간(ms).
        /// 시간이 지나 Connect()가 false를 돌려준 뒤에도 연결 시도는 계속되므로, 나중에 IsConnected가 true가 될 수 있다.
        /// </summary>
        public int ConnectTimeout
        {
            get
            {
                return _ConnectTimeout;
            }
            set
            {
                _ConnectTimeout = value;
            }
        }

        public int ReceiveTimeout
        {
            get
            {
                return _ReceiveTimeout;
            }
            set
            {
                _ReceiveTimeout = value;

                try
                {
                    // 이미 연결된 소켓에도 적용한다.
                    Socket client = _Client;

                    if (client != null)
                    {
                        client.ReceiveTimeout = value;
                    }
                }
                catch (Exception ex)
                {
                    LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
                }
            }
        }
        public int ReceiveBufferSize
        {
            get
            {
                return _ReceiveBufferSize;
            }
            set
            {
                _ReceiveBufferSize = value;
            }
        }

        public int SendTimeout
        {
            get
            {
                return _SendTimeout;
            }
            set
            {
                _SendTimeout = value;

                try
                {
                    Socket client = _Client;

                    if (client != null)
                    {
                        client.SendTimeout = value;
                    }
                }
                catch (Exception ex)
                {
                    LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
                }
            }
        }
        public int SendBufferSize
        {
            get
            {
                return _SendBufferSize;
            }
            set
            {
                _SendBufferSize = value;
            }
        }

        /// <summary>
        /// 이 시간(ms) 동안 통신이 없으면 상대가 살아 있는지 확인하고, 약 10초 동안 응답이 없으면 연결을 끊는다.
        /// 0(기본값)이면 확인하지 않는다. 다음 연결부터 적용된다.
        /// </summary>
        public int KeepAliveTime
        {
            get
            {
                return _keepAliveTime;
            }
            set
            {
                _keepAliveTime = value;
            }
        }

        public ProtocolType ClientType
        {
            get
            {
                return _ClientType;
            }
            set
            {
                _ClientType = value;
            }
        }

        #endregion

        #region 메서드

        /// <summary>
        /// 연결을 시작한다. 이미 연결되었거나 다른 연결 시도가 진행 중이면 null을 돌려준다.
        /// </summary>
        internal IAsyncResult StartConnect(Func<Socket> createSocket)
        {
            lock (_connectLock)
            {
                Socket client = _Client;

                if (client != null)
                {
                    // 진행 중인 시도는 다른 스레드가 기다리고 있거나 늦게 연결될 수 있으므로 건드리지 않는다.
                    if (IsConnecting || IsConnected)
                    {
                        return null;
                    }

                    // 실패했거나 끊긴 소켓이 남아 있으면 다시 연결할 수 없으므로 정리한다.
                    Interlocked.CompareExchange(ref _Client, null, client);

                    client.Close();
                }

                _connectResult = null;

                _Client = client = createSocket();

                if (client.ProtocolType == ProtocolType.Tcp)
                {
                    client.SetKeepAlive(_keepAliveTime);
                }

                return _connectResult = client.BeginConnect(IPAddress.Parse(_IP), _Port, null, client);
            }
        }

        private bool IsConnecting
        {
            get
            {
                return _connectResult != null && _connectResult.IsCompleted == false;
            }
        }

        #endregion
    }
}
