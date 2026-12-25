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
    /// <summary>
    /// 수신만 이벤트로 처리하는 TCP 클라이언트. Connect()와 Send()는 끝날 때까지 호출한 스레드에서 기다린다.
    /// </summary>
    public class SocketClientAsync : ASocketClient
    {
        public delegate void RecvBytesEventHandler(byte[] bytes);
        public delegate void RecvStringEventHandler(string str);

        public override void Dispose()
        {
            Disconnect();

            if (RecvBytesEvent != null)
            {
                foreach (Delegate del in RecvBytesEvent.GetInvocationList())
                {
                    RecvBytesEvent -= (RecvBytesEventHandler)del;
                }
            }

            if (RecvStringEvent != null)
            {
                foreach (Delegate del in RecvStringEvent.GetInvocationList())
                {
                    RecvStringEvent -= (RecvStringEventHandler)del;
                }
            }

            base.Dispose();
        }

        #region Disconnect, Connect

        public virtual void Disconnect()
        {
            // 소켓을 닫으면 수신 콜백이 실행된다. 콜백이 이전 소켓임을 알 수 있도록 _Client를 먼저 비운다.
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
                        StartReceive(ar);
                    }
                    else
                    {
                        // _ConnectTimeout이 지난 뒤에 연결되면 그때 수신을 시작한다.
                        ThreadPool.RegisterWaitForSingleObject(ar.AsyncWaitHandle, LateConnect, ar, Timeout.Infinite, true);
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
            Socket client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            client.ReceiveBufferSize = _ReceiveBufferSize;
            client.SendBufferSize = _SendBufferSize;

            // _ConnectTimeout이 지난 뒤에 연결되는 경우에도 적용되도록 연결 전에 설정한다.
            //client.ReceiveTimeout = _ReceiveTimeout;
            client.SendTimeout = _SendTimeout;

            return client;
        }

        /// <summary>
        /// 연결을 마치고 수신을 시작한다. 기다리는 동안 Disconnect()로 닫은 소켓이면 false를 돌려준다.
        /// </summary>
        private bool StartReceive(IAsyncResult ar)
        {
            Socket client = (Socket)ar.AsyncState;

            if (client != _Client)
            {
                return false;
            }

            client.EndConnect(ar);

            _ReceiveBuffer = new byte[_ReceiveBufferSize];

            client.BeginReceive(_ReceiveBuffer, 0, _ReceiveBuffer.Length, SocketFlags.None, AsyncCallback_Receive, client);

            return true;
        }

        private void LateConnect(object state, bool timedOut)
        {
            try
            {
                if (StartReceive((IAsyncResult)state))
                {
                    LogWrite("Connect", string.Format("Connect OK ({0}:{1})", _IP, _Port));
                }
            }
            catch
            {
                // 연결에 실패한 소켓은 다음 Connect()에서 정리한다.
            }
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

        #region AsyncCallback

        private void AsyncCallback_Receive(IAsyncResult ar)
        {
            Socket socket = (Socket)ar.AsyncState;

            try
            {
                int count = socket.EndReceive(ar);

                if (count > 0)
                {
                    #region RecvBytesEvent

                    byte[] bytes = new byte[count];

                    Array.Copy(_ReceiveBuffer, bytes, count);

                    LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetCommString(bytes));

                    try
                    {
                        RecvBytesEvent?.Invoke(bytes);
                    }
                    catch (Exception ex)
                    {
                        // 사용 프로그램의 처리 오류로 연결을 끊지 않는다.
                        LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
                    }

                    #endregion

                    #region RecvStringEvent

                    string str = Encoding.Default.GetString(bytes);

                    LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetCommString(str));

                    try
                    {
                        RecvStringEvent?.Invoke(str);
                    }
                    catch (Exception ex)
                    {
                        LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
                    }

                    #endregion

                    socket.BeginReceive(_ReceiveBuffer, 0, _ReceiveBuffer.Length, SocketFlags.None, AsyncCallback_Receive, socket);
                }
                else
                {
                    DisconnectCurrent(socket);
                }
            }
            catch (Exception ex)
            {
                // Disconnect()로 이미 닫은 소켓의 콜백이면 오류가 아니다.
                if (socket == _Client)
                {
                    LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));

                    DisconnectCurrent(socket);
                }
            }
        }

        /// <summary>
        /// 이전 소켓의 늦은 콜백이 새로 연결한 소켓을 닫지 않도록, 현재 소켓일 때만 끊는다.
        /// </summary>
        private void DisconnectCurrent(Socket socket)
        {
            if (socket == _Client)
            {
                Disconnect();
            }
        }

        #endregion

        #region 이벤트

        public event RecvBytesEventHandler RecvBytesEvent;
        public event RecvStringEventHandler RecvStringEvent;

        #endregion
    }
}
