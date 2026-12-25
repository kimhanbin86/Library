using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using System.IO.Ports;
using System.Reflection;
using System.Threading;

namespace Library.SerialPorts
{
    public class RS232 : ASerialPort
    {
        // Open()에 실패한 포트. 다음 Open()에서 정리한다.
        private SerialPort _failedPort = null;

        public override void Dispose()
        {
            Close();

            base.Dispose();
        }

        #region Close, Open

        public virtual void Close()
        {
            if (_SerialPort != null)
            {
                _SerialPort.Close();
                _SerialPort.Dispose();
                _SerialPort = null;

                LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Close OK ({0})", _PortName));
            }
        }

        public virtual bool Open()
        {
            try
            {
                // 실패한 포트가 남아 있으면 다시 열 수 없으므로 정리한다. 다른 스레드가 여는 중인 포트는 건드리지 않는다.
                SerialPort failedPort = Interlocked.Exchange(ref _failedPort, null);

                if (failedPort != null && failedPort == _SerialPort && failedPort.IsOpen == false)
                {
                    _SerialPort.Dispose();
                    _SerialPort = null;
                }

                if (_SerialPort == null)
                {
                    SerialPort serialPort = new SerialPort(_PortName, _BaudRate, _Parity, _DataBits, _StopBits);

                    // 여러 스레드가 함께 호출하면 하나만 연다.
                    if (Interlocked.CompareExchange(ref _SerialPort, serialPort, null) == null)
                    {
                        try
                        {
                            serialPort.ReadBufferSize = _ReadBufferSize;
                            serialPort.WriteBufferSize = _WriteBufferSize;

                            serialPort.Open();

                            serialPort.ReadTimeout = _ReadTimeout;
                            serialPort.WriteTimeout = _WriteTimeout;

                            _ReadBuffer = new byte[_ReadBufferSize];
                        }
                        catch
                        {
                            _failedPort = serialPort;

                            throw;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogWrite(MethodBase.GetCurrentMethod().Name, Utility.GetString(ex));
            }

            LogWrite(MethodBase.GetCurrentMethod().Name, string.Format("Open {0} ({1})", IsOpen ? "OK" : "NG", _PortName));

            return IsOpen;
        }

        #endregion

        #region Read

        /// <summary>
        /// Internal Read
        /// </summary>
        public bool Read(ref byte[] bytes, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                int count = _SerialPort.Read(_ReadBuffer, 0, _ReadBuffer.Length);

                if (result = count > 0)
                {
                    bytes = new byte[count];

                    Array.Copy(_ReadBuffer, bytes, count);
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

        public bool Read(ref string str, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                byte[] bytes = null;

                if (result = Read(ref bytes, call, logEnabled))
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

        #region Write

        /// <summary>
        /// Internal Write
        /// </summary>
        public bool Write(byte[] bytes, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                _SerialPort.Write(bytes, 0, bytes.Length);

                result = true;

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

        public bool Write(string str, string call = "Method", bool logEnabled = true)
        {
            bool result = false;
            try
            {
                result = Write(Encoding.Default.GetBytes(str), call, logEnabled);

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
