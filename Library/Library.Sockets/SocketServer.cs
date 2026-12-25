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
    public class SocketServer : ADevice
    {
        private class ClientInfo
        {
            public Socket Client;

            public byte[] ReceiveBuffer;

            public string IP;
            public string Port;
        }

        /// <summary>
        /// 처리 중인 수신 이벤트. 처리하는 동안에는 이벤트로 받은 번호가 항상 그 클라이언트를 가리킨다.
        /// </summary>
        private class ReceiveContext
        {
            public SocketServer Server;

            public int ClientIndex;
            public ClientInfo ClientInfo;

            public volatile bool IsRunning = true;
        }

        public delegate void RecvBytesEventHandler(int clientIndex, byte[] bytes);
        public delegate void RecvStringEventHandler(int clientIndex, string str);

        #region 필드

        private Socket _server = null;

        private bool _isOpen = false;

        private string _ip = "127.0.0.1";
        private int _port = 5200;

        // 접속/수신 콜백이 여러 스레드에서 동시에 접근하므로 목록은 항상 _clientListLock을 잡고 사용한다.
        // lock 안에서는 목록만 다루고 이벤트, 로그, 통신을 호출하지 않는다.
        private List<ClientInfo> _clientList = null;
        private readonly object _clientListLock = new object();

        // 이벤트 핸들러가 Control.Invoke로 부른 코드에도 전달되도록 ThreadStatic 대신 AsyncLocal을 쓴다.
        private static readonly AsyncLocal<ReceiveContext> s_receiveContext = new AsyncLocal<ReceiveContext>();

        private int _receiveBufferSize = 8192;

        private int _sendTimeout = 1000;
        private int _sendBufferSize = 8192;

        private int _keepAliveTime = 0;

        #endregion

        #region 속성

        public bool IsOpen
        {
            get
            {
                return _isOpen;
            }
        }

        public string IP
        {
            get
            {
                return _ip;
            }
            set
            {
                _ip = value;
            }
        }
        public int Port
        {
            get
            {
                return _port;
            }
            set
            {
                _port = value;
            }
        }

        public int ReceiveBufferSize
        {
            get
            {
                return _receiveBufferSize;
            }
            set
            {
                _receiveBufferSize = value;
            }
        }

        public int SendTimeout
        {
            get
            {
                return _sendTimeout;
            }
            set
            {
                _sendTimeout = value;
            }
        }
        public int SendBufferSize
        {
            get
            {
                return _sendBufferSize;
            }
            set
            {
                _sendBufferSize = value;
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

        /// <summary>
        /// 접속한 클라이언트가 하나라도 있으면 true이다.
        /// </summary>
        public bool IsConnected
        {
            get
            {
                lock (_clientListLock)
                {
                    return _clientList.Count > 0;
                }
            }
        }

        #endregion

        #region 메서드

        public SocketServer()
        {
            _clientList = new List<ClientInfo>();
        }

        public override void Dispose()
        {
            Close();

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

        #region Close, Open

        public virtual void Close()
        {
            // 서버를 닫으면 접속 콜백이 실행된다. 콜백이 이전 서버임을 알 수 있도록 _server를 먼저 비운다.
            Socket server = Interlocked.Exchange(ref _server, null);

            if (server != null)
            {
                _isOpen = false;

                server.Close();
                server.Dispose();
            }

            // 끊긴 클라이언트가 곧바로 다시 접속할 수 있으므로 서버를 닫은 뒤에 끊는다.
            Disconnect();

            if (server != null)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Server Close OK ({0}:{1})", _ip, _port));
            }
        }
        public void Disconnect()
        {
            ClientInfo[] clients;

            lock (_clientListLock)
            {
                clients = _clientList.ToArray();
            }

            for (int i = clients.Length - 1; i >= 0; i--)
            {
                Disconnect(clients[i]);
            }
        }

        /// <summary>
        /// 클라이언트 하나를 끊는다.
        /// clientIndex는 접속한 순서(0부터)이다. 고정된 번호가 아니라, 앞 번호의 클라이언트가 끊기면 당겨진다.
        /// 수신 이벤트를 처리하는 동안에는 이벤트로 받은 번호가 항상 그 클라이언트를 가리킨다.
        /// </summary>
        public void Disconnect(int clientIndex)
        {
            ClientInfo clientInfo = GetReceivingClient(clientIndex);

            if (clientInfo == null)
            {
                lock (_clientListLock)
                {
                    if (CheckClientIndex(clientIndex))
                    {
                        clientInfo = _clientList[clientIndex];
                    }
                }
            }

            if (clientInfo != null)
            {
                Disconnect(clientInfo);
            }
        }
        private void Disconnect(ClientInfo clientInfo)
        {
            try
            {
                lock (_clientListLock)
                {
                    // 다른 스레드가 이미 끊은 클라이언트
                    if (_clientList.Remove(clientInfo) == false)
                    {
                        return;
                    }
                }

                clientInfo.Client.Close();
                clientInfo.Client.Dispose();

                LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Client({0}:{1}) Disconnect OK", clientInfo.IP, clientInfo.Port));
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
        }

        public virtual bool Open()
        {
            try
            {
                if (_server == null)
                {
                    Socket server = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

                    try
                    {
                        server.Bind(new IPEndPoint(IPAddress.Parse(_ip), _port));
                        server.Listen((int)SocketOptionName.MaxConnections);

                        _server = server;

                        server.BeginAccept(AsyncCallback_Accept, server);

                        _isOpen = true;
                    }
                    catch
                    {
                        // 실패한 소켓을 남겨 두면 다음 Open()이 다시 시도하지 않는다.
                        Interlocked.CompareExchange(ref _server, null, server);

                        server.Close();

                        throw;
                    }
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }

            LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Server Open {0} ({1}:{2})", _isOpen ? "OK" : "NG", _ip, _port));

            return _isOpen;
        }

        #endregion

        #region Send

        /// <summary>
        /// Internal Send
        /// clientIndex는 접속한 순서(0부터)이다. 고정된 번호가 아니라, 앞 번호의 클라이언트가 끊기면 당겨진다.
        /// 수신 이벤트를 처리하는 동안에는 이벤트로 받은 번호가 항상 그 클라이언트를 가리킨다.
        /// </summary>
        public bool Send(int clientIndex, byte[] bytes, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                ClientInfo clientInfo = GetClientInfo(clientIndex);

                result = clientInfo.Client.Send(bytes, 0, bytes.Length, SocketFlags.None) == bytes.Length;

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), string.Format("Client({0}:{1})={2}", clientInfo.IP, clientInfo.Port, Utility.GetCommString(bytes)));
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        /// <summary>
        /// 클라이언트 하나에 보낸다.
        /// clientIndex는 접속한 순서(0부터)이다. 고정된 번호가 아니라, 앞 번호의 클라이언트가 끊기면 당겨진다.
        /// 수신 이벤트를 처리하는 동안에는 이벤트로 받은 번호가 항상 그 클라이언트를 가리킨다.
        /// </summary>
        public bool Send(int clientIndex, string str, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                ClientInfo clientInfo = GetClientInfo(clientIndex);

                result = Send(clientIndex, Encoding.Default.GetBytes(str), call, logEnabled);

                if (result && logEnabled)
                {
                    LogWrite(string.Format("{0}::{1}", call, MethodBase.GetCurrentMethod().Name), string.Format("Client({0}:{1})={2}", clientInfo.IP, clientInfo.Port, Utility.GetCommString(str)));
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

        private void AsyncCallback_Accept(IAsyncResult ar)
        {
            Socket server = (Socket)ar.AsyncState;

            ClientInfo clientInfo = null;

            try
            {
                clientInfo = AddClient(server.EndAccept(ar));

                clientInfo.Client.BeginReceive(clientInfo.ReceiveBuffer, 0, clientInfo.ReceiveBuffer.Length, SocketFlags.None, AsyncCallback_Receive, clientInfo);

                LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Client({0}:{1}) Connect OK", clientInfo.IP, clientInfo.Port));
            }
            catch (Exception ex)
            {
                // 접속 직후 끊긴 클라이언트의 오류이므로 그 클라이언트만 정리하고 서버는 유지한다.
                if (server == _server)
                {
                    LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
                }

                if (clientInfo != null)
                {
                    Disconnect(clientInfo);
                }
            }

            // Close()로 이미 닫은 서버의 콜백이면 새로 연 서버를 건드리지 않고 끝낸다.
            if (server != _server)
            {
                if (clientInfo != null)
                {
                    Disconnect(clientInfo);
                }

                return;
            }

            try
            {
                server.BeginAccept(AsyncCallback_Accept, server);
            }
            catch (Exception ex)
            {
                if (server == _server)
                {
                    LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));

                    Close();
                }
            }
        }

        private void AsyncCallback_Receive(IAsyncResult ar)
        {
            ClientInfo clientInfo = (ClientInfo)ar.AsyncState;

            try
            {
                int count = clientInfo.Client.EndReceive(ar);

                if (count > 0)
                {
                    byte[] bytes = new byte[count];

                    Array.Copy(clientInfo.ReceiveBuffer, bytes, count);

                    LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Client({0}:{1})={2}", clientInfo.IP, clientInfo.Port, Utility.GetCommString(bytes)));

                    // 다른 클라이언트가 끊기면 번호가 바뀌므로 이벤트를 호출하기 직전에 구한다.
                    int clientIndex = GetClientIndex(clientInfo);

                    if (clientIndex >= 0)
                    {
                        ReceiveContext context = EnterReceive(clientIndex, clientInfo);

                        try
                        {
                            RecvBytesEvent?.Invoke(clientIndex, bytes);
                        }
                        catch (Exception ex)
                        {
                            // 사용 프로그램의 처리 오류로 연결을 끊지 않는다.
                            LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
                        }
                        finally
                        {
                            ExitReceive(context);
                        }
                    }

                    string str = Encoding.Default.GetString(bytes);

                    LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Client({0}:{1})={2}", clientInfo.IP, clientInfo.Port, Utility.GetCommString(str)));

                    clientIndex = GetClientIndex(clientInfo);

                    if (clientIndex >= 0)
                    {
                        ReceiveContext context = EnterReceive(clientIndex, clientInfo);

                        try
                        {
                            RecvStringEvent?.Invoke(clientIndex, str);
                        }
                        catch (Exception ex)
                        {
                            LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
                        }
                        finally
                        {
                            ExitReceive(context);
                        }
                    }

                    clientInfo.Client.BeginReceive(clientInfo.ReceiveBuffer, 0, clientInfo.ReceiveBuffer.Length, SocketFlags.None, AsyncCallback_Receive, clientInfo);
                }
                else
                {
                    Disconnect(clientInfo);
                }
            }
            catch (Exception ex)
            {
                // Disconnect()로 이미 끊은 클라이언트의 콜백이면 오류가 아니다.
                if (GetClientIndex(clientInfo) >= 0)
                {
                    LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));

                    Disconnect(clientInfo);
                }
            }
        }

        #endregion

        #region Method

        private ClientInfo AddClient(Socket client)
        {
            try
            {
                ClientInfo clientInfo = new ClientInfo();

                clientInfo.Client = client;

                clientInfo.Client.ReceiveBufferSize = _receiveBufferSize;
                clientInfo.Client.SendBufferSize = _sendBufferSize;

                clientInfo.Client.SendTimeout = _sendTimeout;
                clientInfo.Client.SetKeepAlive(_keepAliveTime);

                clientInfo.ReceiveBuffer = new byte[_receiveBufferSize];

                clientInfo.IP   = GetClientIP  (client);
                clientInfo.Port = GetClientPort(client);

                lock (_clientListLock)
                {
                    _clientList.Add(clientInfo);
                }

                return clientInfo;
            }
            catch
            {
                client.Close();

                throw;
            }
        }

        private bool CheckClientIndex(int clientIndex)
        {
            return clientIndex >= 0 && clientIndex < _clientList.Count;
        }

        private ClientInfo GetClientInfo(int clientIndex)
        {
            ClientInfo clientInfo = GetReceivingClient(clientIndex);

            if (clientInfo != null)
            {
                return clientInfo;
            }

            lock (_clientListLock)
            {
                return _clientList[clientIndex];
            }
        }

        private ReceiveContext EnterReceive(int clientIndex, ClientInfo clientInfo)
        {
            ReceiveContext context = new ReceiveContext { Server = this, ClientIndex = clientIndex, ClientInfo = clientInfo };

            s_receiveContext.Value = context;

            return context;
        }

        private void ExitReceive(ReceiveContext context)
        {
            // 핸들러가 시작한 다른 스레드에도 context가 전달되므로, 처리가 끝나면 더 쓰지 않도록 표시한다.
            context.IsRunning = false;

            s_receiveContext.Value = null;
        }

        /// <summary>
        /// 이벤트를 처리하는 중에 그 이벤트의 번호를 사용했으면 해당 클라이언트를, 아니면 null을 돌려준다.
        /// </summary>
        private ClientInfo GetReceivingClient(int clientIndex)
        {
            ReceiveContext context = s_receiveContext.Value;

            if (context != null && context.IsRunning && context.Server == this && context.ClientIndex == clientIndex)
            {
                return context.ClientInfo;
            }
            return null;
        }

        private int GetClientIndex(ClientInfo clientInfo)
        {
            lock (_clientListLock)
            {
                return _clientList.IndexOf(clientInfo);
            }
        }

        private string GetClientIP(Socket client)
        {
            string result = string.Empty;
            try
            {
                result = client.RemoteEndPoint.ToString().Split(':')[0];
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }
        private string GetClientPort(Socket client)
        {
            string result = string.Empty;
            try
            {
                result = client.RemoteEndPoint.ToString().Split(':')[1];
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
            return result;
        }

        #endregion

        #endregion

        #region 이벤트

        public event RecvBytesEventHandler RecvBytesEvent;
        public event RecvStringEventHandler RecvStringEvent;

        #endregion
    }
}
