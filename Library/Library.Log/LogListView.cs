using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using System.Drawing;
using System.Windows.Forms;

namespace Library.Log
{
    public class LogListView : ListView
    {
        public LogListView()
        {
            SetProperties();

            AddColumns();
        }

        private void SetProperties()
        {
            BackColor = Color.Black;
            ForeColor = Color.Yellow;

            DoubleBuffered = true;

            FullRowSelect = true;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            MultiSelect = false;
            TabStop = false;
            View = View.Details;
        }

        private enum LogColumn
        {
            DATE,
            TIME,
            CALL,
            TEXT,
        }
        private void AddColumns()
        {
            string[] columns = Enum.GetNames(typeof(LogColumn));

            for (int i = 0; i < columns.Length; i++)
            {
                Columns.Add(columns[i], 100);
            }
        }

        public void AddListViewItem(Msg msg)
        {
            try
            {
                if (InvokeRequired)
                {
                    // Invoke로 UI를 기다리면 lock을 잡고 로그를 남기는 스레드와 UI가 서로 기다리다 멈출 수 있다.
                    BeginInvoke((MethodInvoker)delegate { AddListViewItem(msg); });

                    return;
                }

                if (Items.Count >= 10000)
                {
                    Items.Clear();
                }

                Items.Add(new ListViewItem(new string[] { msg.date, msg.time, msg.call, msg.text }));

                Items[Items.Count - 1].EnsureVisible();
            }
            catch
            {
            }
        }
    }
}
