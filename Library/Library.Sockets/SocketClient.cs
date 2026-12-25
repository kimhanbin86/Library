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
    public class SocketClient : ASocketClient
    {
        public override void Dispose()
        {
            Disconnect();

            base.Dispose();
        }

        #region Disconnect, Connect

        public virtual void Disconnect()
        {
            // 여러 스레드가 함께 호출해도, 그 사이 새로 연결한 소켓을 닫지 않은 채 버리지 않도록 _Client를 먼저 비운다.
            Socket client = Interlocked.Exchange(ref _Client, null);

            if (client != null)
            {
                client.Close();
                client.Dispose();

                LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Disconnect OK ({0}:{1})", _IP, _Port));
            }
        }

        public virtual bool Connect()
        {
            try
            {
                IAsyncResult ar = StartConnect(CreateSocket);

                if (ar != null)
                {
                    if (ar.AsyncWaitHandle.WaitOne(_ConnectTimeout, false))
                    {
                        Socket client = (Socket)ar.AsyncState;

                        // 기다리는 동안 Disconnect()로 닫은 소켓이면 끝낸다.
                        if (client == _Client)
                        {
                            client.EndConnect(ar);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }

            LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Connect {0} ({1}:{2})", IsConnected ? "OK" : "NG", _IP, _Port));

            return IsConnected;
        }

        private Socket CreateSocket()
        {
            Socket client = null;

            switch (_ClientType)
            {
                case ProtocolType.Tcp:
                    client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    break;


                case ProtocolType.Udp:
                    client = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

                    _ServerEP = new IPEndPoint(IPAddress.Parse(_IP), _Port);
                    break;
            }

            client.ReceiveBufferSize = _ReceiveBufferSize;
            client.SendBufferSize = _SendBufferSize;

            // _ConnectTimeout이 지난 뒤에 연결되는 경우에도 적용되도록 연결 전에 설정한다.
            // 연결 후에 설정하면 늦게 연결된 소켓의 Receive가 무한정 기다린다.
            client.ReceiveTimeout = _ReceiveTimeout;
            client.SendTimeout = _SendTimeout;

            _ReceiveBuffer = new byte[_ReceiveBufferSize];

            return client;
        }

        #endregion

        #region Receive

        /// <summary>
        /// Internal Receive
        /// </summary>
        public bool Receive(ref byte[] bytes, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                int count = _Client.Receive(_ReceiveBuffer, 0, _ReceiveBuffer.Length, SocketFlags.None);

                if (result = count > 0)
                {
                    bytes = new byte[count];

                    Array.Copy(_ReceiveBuffer, bytes, count);
                }

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), Utility.GetCommString(bytes));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        public bool Receive(ref string str, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                byte[] bytes = null;

                if (result = Receive(ref bytes, call, logEnabled))
                {
                    str = Encoding.Default.GetString(bytes);
                }

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), Utility.GetCommString(str));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        #endregion

        #region ReceiveFrom

        /// <summary>
        /// Internal ReceiveFrom
        /// </summary>
        public bool ReceiveFrom(ref byte[] bytes, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                IPEndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                EndPoint remoteEP = (EndPoint)sender;

                int count = _Client.ReceiveFrom(_ReceiveBuffer, 0, _ReceiveBuffer.Length, SocketFlags.None, ref remoteEP);

                if (result = count > 0)
                {
                    bytes = new byte[count];

                    Array.Copy(_ReceiveBuffer, bytes, count);
                }

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), Utility.GetCommString(bytes));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        public bool ReceiveFrom(ref string str, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                byte[] bytes = null;

                if (result = ReceiveFrom(ref bytes, call, logEnabled))
                {
                    str = Encoding.Default.GetString(bytes);
                }

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), Utility.GetCommString(str));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        #endregion

        #region Send

        /// <summary>
        /// Internal Send
        /// </summary>
        public bool Send(byte[] bytes, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                result = _Client.Send(bytes, 0, bytes.Length, SocketFlags.None) == bytes.Length;

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), Utility.GetCommString(bytes));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        public bool Send(string str, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                result = Send(Encoding.Default.GetBytes(str), call, logEnabled);

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), Utility.GetCommString(str));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        #endregion

        #region SendTo

        /// <summary>
        /// Internal SendTo
        /// </summary>
        public bool SendTo(byte[] bytes, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                result = _Client.SendTo(bytes, 0, bytes.Length, SocketFlags.None, _ServerEP) == bytes.Length;

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), Utility.GetCommString(bytes));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        public bool SendTo(string str, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                result = SendTo(Encoding.Default.GetBytes(str), call, logEnabled);

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), Utility.GetCommString(str));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        #endregion
    }
}
