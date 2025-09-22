using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HALCON_app1
{
    public partial class BlobThresholdDialog : Form
    {
        // 对外暴露的阈值属性（供外部获取用户输入的值）
        public int MinGray { get; private set; }
        public int MaxGray { get; private set; }

        public BlobThresholdDialog()
        {
            InitializeComponent();
            // 初始化文本框默认值（与Blob类默认值一致）
            textBox1.Text = "45";
            textBox2.Text = "70";
        }

        private void BlobThresholdDialog_Load(object sender, EventArgs e)
        {

        }

        private void label1_Click(object sender, EventArgs e)
        {

        }

        private void textBox1_TextChanged(object sender, EventArgs e)
        {

        }

        private void textBox2_TextChanged(object sender, EventArgs e)
        {

        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            // 1. 验证最小灰度值输入（必须是0-255的整数）
            if (!int.TryParse(textBox1.Text, out int minGray) || minGray < 0 || minGray > 255)
            {
                MessageBox.Show("请输入有效的最小灰度值（0-255之间的整数）！", "输入错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                textBox1.Focus(); // 让错误的文本框获得焦点
                return;
            }

            // 2. 验证最大灰度值输入（必须是0-255的整数，且大于最小灰度值）
            if (!int.TryParse(textBox2.Text, out int maxGray) || maxGray < 0 || maxGray > 255)
            {
                MessageBox.Show("请输入有效的最大灰度值（0-255之间的整数）！", "输入错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                textBox2.Focus();
                return;
            }
            if (maxGray < minGray)
            {
                MessageBox.Show("最大灰度值不能小于最小灰度值！", "输入错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                textBox2.Focus();
                return;
            }

            // 3. 验证通过：赋值给属性并关闭对话框
            MinGray = minGray;
            MaxGray = maxGray;
            this.DialogResult = DialogResult.OK; // 设置对话框结果为“确认”
            this.Close();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.Cancel;
            this.Close();
        }
    }
}
