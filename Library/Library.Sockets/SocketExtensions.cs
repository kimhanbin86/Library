using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    public static class SocketExtensions
    {
        public static bool IsConnected(this Socket socket)
        {
            try
            {
                if (socket.Poll(1, SelectMode.SelectRead) == false || socket.Available > 0)
                {
                    return true;
                }

                // 상대가 연결을 끊으면 읽을 데이터가 없는데도 읽을 수 있는 상태가 된다.
                // 다른 스레드가 방금 도착한 데이터를 먼저 읽었을 때도 잠깐 그렇게 보이므로 다시 확인한다.
                for (int i = 0; i < 2; i++)
                {
                    if (socket.Poll(0, SelectMode.SelectRead) == false || socket.Available > 0)
                    {
                        return true;
                    }
                }
                return false;
            }
            catch (SocketException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                // 확인하는 동안 다른 스레드가 닫은 소켓
                return false;
            }
        }

        internal static void SetKeepAlive(this Socket socket, int time)
        {
            if (time > 0)
            {
                // struct tcp_keepalive { u_long onoff; u_long keepalivetime; u_long keepaliveinterval; }
                byte[] values = new byte[12];

                BitConverter.GetBytes(1u).CopyTo(values, 0);
                BitConverter.GetBytes((uint)time).CopyTo(values, 4);
                BitConverter.GetBytes(1000u).CopyTo(values, 8);

                socket.IOControl(IOControlCode.KeepAliveValues, values, null);
            }
        }
    }
}
