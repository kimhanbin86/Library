using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using System.Diagnostics;
using System.Reflection;
using System.Threading;

using MQTTnet;
using MQTTnet.Client.Options;
using MQTTnet.Client.Receiving;
using MQTTnet.Extensions.ManagedClient;
using MQTTnet.Protocol;

namespace Library.MQTT
{
    public struct MQTTClientMessage
    {
        public string Topic;
        public int Length;
        public byte[] Payload;
        public string Message;
    }

    public class MQTTClient : ADevice
    {
        public delegate void MessageReceivedEventHandler(MQTTClientMessage message);

        #region 필드

        private IManagedMqttClient _mqttClient = null;

        // Connect()가 아직 연결을 기다리고 있는 클라이언트. _connectLock을 잡고 바꾼다.
        private IManagedMqttClient _connectingClient = null;
        private readonly object _connectLock = new object();

        private bool _isIPOnly = false;

        private string _ip = "127.0.0.1";
        private int _port = 5200;
        private string _clientId = "ClientId";

        private int _timeout = 1000;

        private List<string> _subscribeList = null;

        #endregion

        #region 속성

        public bool IsStarted
        {
            get
            {
                if (_mqttClient != null)
                {
                    return _mqttClient.IsStarted;
                }
                return false;
            }
        }
        public bool IsConnected
        {
            get
            {
                if (_mqttClient != null)
                {
                    return _mqttClient.IsConnected;
                }
                return false;
            }
        }

        /// <summary>
        /// true이면 Port 설정을 무시하고 MQTT 기본 포트(1883)로 연결한다.
        /// </summary>
        public bool IsIPOnly
        {
            get
            {
                return _isIPOnly;
            }
            set
            {
                _isIPOnly = value;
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
        public string ClientId
        {
            get
            {
                return _clientId;
            }
            set
            {
                _clientId = value;
            }
        }

        /// <summary>
        /// Connect, Publish, Subscribe가 기다리는 시간(ms). Connect는 500ms보다 짧게 설정해도 500ms를 기다린다.
        /// </summary>
        public int Timeout
        {
            get
            {
                return _timeout;
            }
            set
            {
                _timeout = value;
            }
        }

        #endregion

        #region 메서드

        public MQTTClient()
        {
            _subscribeList = new List<string>();
        }

        public override void Dispose()
        {
            Disconnect();

            if (MessageReceivedEvent != null)
            {
                foreach (Delegate del in MessageReceivedEvent.GetInvocationList())
                {
                    MessageReceivedEvent -= (MessageReceivedEventHandler)del;
                }
            }

            base.Dispose();
        }

        #region Disconnect, Connect

        public void Disconnect()
        {
            Disconnect(_mqttClient);
        }
        private void Disconnect(IManagedMqttClient client)
        {
            // 다른 스레드가 이미 끊었거나 새로 연결한 뒤이면 새 연결을 건드리지 않는다.
            if (client != null && Interlocked.CompareExchange(ref _mqttClient, null, client) == client)
            {
                Unsubscribe(client);

                // 연결되어 있지 않으면 마무리로 보낼 것이 없으므로 짧게만 기다린다.
                int waitTime = client.IsConnected ? Math.Max(_timeout, 500) : 500;

                // 네트워크가 끊겼거나 브로커가 응답하지 않으면 MQTTnet 정리에 최대 10초가 걸린다.
                // 호출한 스레드(UI)가 그동안 멈추지 않도록 제한 시간까지만 기다리고 나머지는 백그라운드에서 끝낸다.
                Task task = Task.Run(() =>
                {
                    try
                    {
                        client.StopAsync();
                        client.Dispose();
                    }
                    catch (Exception ex)
                    {
                        LogWrite("Disconnect", Utility.GetString(ex));
                    }
                });

                task.Wait(waitTime);

                LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Disconnect OK ({0})", _clientId));
            }
        }

        /// <summary>
        /// 브로커에 연결한다. 연결되거나 Timeout이 지나면 결과를 돌려준다.
        /// 500ms까지는 호출한 스레드에서 기다리고, 그 뒤로는 호출한 스레드를 놓아준다.
        /// UI 스레드에서 .Result나 .Wait()로 부르면 화면이 오래 멈추지 않도록 500ms 정도만 기다린다. Timeout까지 기다리려면 await를 사용한다.
        /// </summary>
        public async Task<bool> Connect()
        {
            SynchronizationContext context = SynchronizationContext.Current;

            IManagedMqttClient client = null;

            bool isStarted = false;     // 이 호출이 연결을 시작했는지
            bool isConnecting = false;  // 앞선 Connect()가 아직 기다리는 중인지

            try
            {
                lock (_connectLock)
                {
                    if (_mqttClient == null)
                    {
                        _mqttClient = _connectingClient = new MqttFactory().CreateManagedMqttClient();

                        isStarted = true;
                    }

                    client = _mqttClient;

                    isConnecting = isStarted == false && client == _connectingClient;
                }

                if (isStarted)
                {
                    client.ApplicationMessageReceivedHandler = new MqttApplicationMessageReceivedHandlerDelegate(OnMessageReceived);

                    #region ManagedMqttClientOptions

                    ManagedMqttClientOptions options = new ManagedMqttClientOptions();

                    if (_isIPOnly)
                    {
                        options.ClientOptions = new MqttClientOptions()
                        {
                            ClientId = _clientId,

                            ChannelOptions = new MqttClientTcpOptions
                            {
                                Server = _ip,
                            }
                        };
                    }
                    else
                    {
                        options.ClientOptions = new MqttClientOptions()
                        {
                            ClientId = _clientId,

                            ChannelOptions = new MqttClientTcpOptions
                            {
                                Server = _ip,
                                Port = _port,
                            }
                        };
                    }

                    options.AutoReconnectDelay = TimeSpan.FromSeconds(1);

                    #endregion

                    Stopwatch stopwatch = Stopwatch.StartNew();

                    await client.StartAsync(options).ConfigureAwait(false);

                    // await 없이 부르고 바로 IsConnected를 확인하는 프로그램이 있으므로 500ms까지는 호출한 스레드에서 기다린다.
                    while (client.IsConnected == false && client == _mqttClient && stopwatch.ElapsedMilliseconds < 500)
                    {
                        Thread.Sleep(10);
                    }

                    // 그 뒤로는 호출한 스레드(UI)를 놓아주고 Timeout까지 기다린다.
                    if (client.IsConnected == false && await IsBlocked(context).ConfigureAwait(false) == false)
                    {
                        while (client.IsConnected == false && client == _mqttClient && stopwatch.ElapsedMilliseconds < _timeout)
                        {
                            await Task.Delay(10).ConfigureAwait(false);
                        }
                    }
                }
                else if (isConnecting && await IsBlocked(context).ConfigureAwait(false) == false)
                {
                    // 앞선 Connect()가 시작한 연결을 끊지 않고 결과만 함께 기다린다.
                    while (client.IsConnected == false && client == _mqttClient && client == _connectingClient)
                    {
                        await Task.Delay(10).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex)
            {
                LogWrite("Connect", Utility.GetString(ex));
            }
            finally
            {
                if (isStarted)
                {
                    lock (_connectLock)
                    {
                        if (client == _connectingClient)
                        {
                            _connectingClient = null;
                        }
                    }
                }
            }

            bool result = client != null && client == _mqttClient && client.IsConnected;

            LogWrite("Connect", string.Format("Connect {0} ({1})", result ? "OK" : "NG", _clientId));

            if (result == false && isConnecting == false)
            {
                Disconnect(client);
            }

            return result;
        }

        /// <summary>
        /// 호출한 UI 스레드가 .Result나 .Wait()로 멈춰 있는지 확인한다. 멈춰 있지 않으면 보낸 메시지를 바로 처리한다.
        /// </summary>
        private static async Task<bool> IsBlocked(SynchronizationContext context)
        {
            if (context == null)
            {
                return false;
            }

            TaskCompletionSource<bool> response = new TaskCompletionSource<bool>();

            context.Post(state => response.TrySetResult(true), null);

            return await Task.WhenAny(response.Task, Task.Delay(100)).ConfigureAwait(false) != response.Task;
        }

        #endregion

        private void OnMessageReceived(MqttApplicationMessageReceivedEventArgs e)
        {
            #region Message

            // 내용이 없는 메시지는 Payload가 null이다.
            byte[] payload = e.ApplicationMessage.Payload ?? new byte[0];

            MQTTClientMessage message = new MQTTClientMessage();

            message.Topic = e.ApplicationMessage.Topic;
            message.Length = payload.Length;
            message.Payload = new byte[message.Length];
            Array.Copy(payload, message.Payload, message.Length);
            message.Message = Encoding.UTF8.GetString(payload);

            #endregion

            try
            {
                MessageReceivedEvent?.Invoke(message);
            }
            catch (Exception ex)
            {
                // MQTTnet이 예외를 알리지 않으므로 사용 프로그램의 처리 오류를 로그로 남긴다.
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }

            LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Topic=[{0}], Len=[{1}], Message=[{2}]", message.Topic, message.Length, message.Message));
        }

        public string[] GetSubscribeList()
        {
            lock (_subscribeList)
            {
                return _subscribeList.ToArray();
            }
        }

        /// <summary>
        /// 메시지를 전송 대기열에 넣는다.
        /// true는 대기열에 넣었다는 뜻이다. 브로커가 꺼져 있어도 true이며, 전송은 연결된 뒤에 이루어진다.
        /// </summary>
        public async Task<bool> Publish(string topic, string message)
        {
            bool result = false;
            try
            {
                Task task = _mqttClient.PublishAsync(builder => builder.WithTopic(topic).WithPayload(message));

                // UI 스레드에서 .Result로 기다려도 멈추지 않도록 UI 스레드로 돌아가지 않는다.
                if (await Task.WhenAny(task, Task.Delay(_timeout)).ConfigureAwait(false) == task)
                {
                    LogWrite("Publish", string.Format("Topic=[{0}], Message=[{1}]", topic, message));

                    result = true;
                }
            }
            catch (Exception ex)
            {
                LogWrite("Publish", Utility.GetString(ex));
            }
            return result;
        }

        public async Task<bool> Subscribe(string topic)
        {
            bool result = false;
            try
            {
                Task task = _mqttClient.SubscribeAsync(new MqttTopicFilter { Topic = topic, QualityOfServiceLevel = MqttQualityOfServiceLevel.AtMostOnce });

                if (await Task.WhenAny(task, Task.Delay(_timeout)).ConfigureAwait(false) == task)
                {
                    lock (_subscribeList)
                    {
                        _subscribeList.Add(topic);
                    }

                    LogWrite("Subscribe", string.Format("Subscribe Topic=[{0}]", topic));

                    result = true;
                }
            }
            catch (Exception ex)
            {
                LogWrite("Subscribe", Utility.GetString(ex));
            }
            return result;
        }

        private void Unsubscribe(IManagedMqttClient client)
        {
            try
            {
                string[] topics;

                lock (_subscribeList)
                {
                    topics = _subscribeList.ToArray();

                    _subscribeList.Clear();
                }

                if (topics.Length > 0)
                {
                    client.UnsubscribeAsync(topics);
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }
        }

        #endregion

        #region 이벤트

        public event MessageReceivedEventHandler MessageReceivedEvent;

        #endregion
    }
}
