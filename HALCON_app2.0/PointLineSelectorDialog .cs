using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using static HALCON_app1.Form1;

namespace HALCON_app1
{
    public partial class PointLineSelectorDialog : Form
    {
        public LineFitting SelectedLine { get; private set; }
        public CircleFitting SelectedCircle { get; private set; }

        public PointLineSelectorDialog(List<LineFitting> lines, List<CircleFitting> circles)
        {
            InitializeComponent();

            // 绑定直线列表（显示索引+1，方便用户识别）
            comboBoxLine.DataSource = lines;
            comboBoxLine.DisplayMember = "DisplayName";

            // 绑定圆列表
            comboBoxCircle.DataSource = circles;
            comboBoxCircle.DisplayMember = "DisplayName";
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            SelectedLine = comboBoxLine.SelectedItem as LineFitting;
            SelectedCircle = comboBoxCircle.SelectedItem as CircleFitting;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void PointLineSelectorDialog_Load(object sender, EventArgs e)
        {

        }
    }
}
