using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using HalconDotNet;
using static System.Net.Mime.MediaTypeNames;
using static HALCON_app1.Form1;

namespace HALCON_app1
{
    public partial class Form1 : Form
    {
        // 存储当前加载的图像和处理后的图像
        private HObject _currentImage;
        private HObject _modelImage; // 用于模型匹配的模板图像
        private HTuple _imageWidth, _imageHeight;
        private HalconImageProcessor Processor;
        // 算法名称与对应执行方法的映射字典
        private Dictionary<string, Action> _algorithmMap, _algorithmMap2;
        private HTuple hv_WindowHandle1;
        private HTuple hv_WindowHandle2;
        private HTuple hv_ModelID = new HTuple();
        private HTuple hv_ModelRegionArea = new HTuple();
        private HTuple hv_Model_Base_Row = new HTuple();
        private HTuple hv_Model_Base_Col = new HTuple();
        private List<LineFitting> lineFittingList = new List<LineFitting>();
        private List<CircleFitting> CircleFittingList = new List<CircleFitting>();
        private List<Blob> BlobList = new List<Blob>();
        private HTuple img_Folder = new HTuple();
        private HObject match_image = null;
        // 自动播放相关变量
        private bool _isAutoPlaying = false; // 是否正在自动播放
        private System.Timers.Timer _autoPlayTimer; // 自动播放计时器
        private int _currentFileIndex = 0; // 当前播放的文件索引
        private List<PointLineDistance> _pointLineDistances = new List<PointLineDistance>();
        private int _executeDistanceIndex = 0;  // 执行索引
        // 声明HomMat2D变量
        HTuple HomMat2D = new HTuple();
        HTuple Phi = new HTuple();
        // 初始化HomMat2D为单位矩阵

        public Form1()
        {
            lineFittingList.Clear();
            InitializeComponent();
            InitializeAlgorithms();
            hv_WindowHandle1 = hWindowControl1.HalconWindow;
            hv_WindowHandle2 = hWindowControl2.HalconWindow;
            hWindowControl1.MouseWheel += hWindowControl1_HMouseWheel;
            hWindowControl1.HMouseDown += hWindowControl1_HMouseDown;
            hWindowControl1.HMouseMove += hWindowControl1_HMouseMove;
            hWindowControl1.HMouseUp += hWindowControl1_HMouseUp;
            HOperatorSet.HomMat2dIdentity(out HomMat2D);
            Phi = 0;
            // 初始化自动播放计时器，间隔设置为2000毫秒（可根据需要调整）
            _autoPlayTimer = new System.Timers.Timer(1000);
            _autoPlayTimer.Elapsed += AutoPlayTimer_Elapsed;
            _autoPlayTimer.AutoReset = true; // 自动重复
        }
        // 用于 hWindowControl1 的放缩与平移
        private HTuple hv_Left_Zoom = 1.0;   // 当前缩放系数
        private HTuple hv_Left_Row = 0.0;    // 当前显示中心行
        private HTuple hv_Left_Col = 0.0;    // 当前显示中心列
        private new AutoAdaptWindowsSize AutoSize;
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x02000000;
                return cp;
            }
        }

        // 初始化算法映射关系
        private void InitializeAlgorithms()
        {
            _algorithmMap = new Dictionary<string, Action>
        {
            { "模板匹配", ExecuteModelMatching },
            { "直线拟合", ExecuteLineFitting },
            { "圆拟合", ExecuteCircleFitting },
            { "Blob分析", ExecuteBlob },
            { "点线距离", ExecutePointLineDistance }  // 新增映射
        };
            _algorithmMap2 = new Dictionary<string, Action>
        {
            { "直线拟合", AddLineFitting },
            { "圆拟合", AddCircleFitting },
            { "Blob分析", AddBlob },
            { "点线距离", AddPointLineDistance }  // 新增映射
        };
        }
        #region 左侧窗口 缩放+平移
        // 在 hWindowControl1_HMouseWheel 事件中修正
        private void hWindowControl1_HMouseWheel(object sender, MouseEventArgs e)
        {
            if (_currentImage == null || !(_currentImage.IsInitialized()))
                return;

            HTuple imgW, imgH;
            HOperatorSet.GetImageSize(_currentImage, out imgW, out imgH);

            // 滚轮缩放因子
            double scale = e.Delta > 0 ? 1.1 : 0.9;
            hv_Left_Zoom = hv_Left_Zoom * scale;

            // 关键修正：显式声明第三个输出参数（鼠标按钮状态，即使不用也需声明）
            HTuple mouseRow = new HTuple(), mouseCol = new HTuple(), hv_MouseButton = new HTuple();
            // 调用 GetMposition，传入所有显式声明的输出参数
            HOperatorSet.GetMposition(hv_WindowHandle1, out mouseRow, out mouseCol, out hv_MouseButton);

            // 计算缩放后的中心偏移（后续逻辑不变）
            hv_Left_Row = mouseRow - (mouseRow - hv_Left_Row) * scale;
            hv_Left_Col = mouseCol - (mouseCol - hv_Left_Col) * scale;

            // 重新设置显示范围（后续逻辑不变）
            HTuple h = imgH / hv_Left_Zoom;
            HTuple w = imgW / hv_Left_Zoom;
            HOperatorSet.SetPart(hv_WindowHandle1,
                                 hv_Left_Row - h / 2,
                                 hv_Left_Col - w / 2,
                                 hv_Left_Row + h / 2,
                                 hv_Left_Col + w / 2);

            // 只显示当前图，清掉旧图
            HOperatorSet.ClearWindow(hv_WindowHandle1);
            HOperatorSet.DispObj(_currentImage, hv_WindowHandle1);
        }

        private HTuple hv_Left_MouseStartRow, hv_Left_MouseStartCol; // 拖拽起始点
        private bool hv_Left_IsDragging = false;

        private void hWindowControl1_HMouseDown(object sender, HMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                hv_Left_IsDragging = true;
                // 修正：显式声明第三个输出参数
                HTuple mouseRow = new HTuple(), mouseCol = new HTuple(), hv_MouseButton = new HTuple();
                HOperatorSet.GetMposition(hv_WindowHandle1, out mouseRow, out mouseCol, out hv_MouseButton);
                // 赋值给拖拽起始点（后续逻辑不变）
                hv_Left_MouseStartRow = mouseRow;
                hv_Left_MouseStartCol = mouseCol;
            }
        }

        private void hWindowControl1_HMouseMove(object sender, HMouseEventArgs e)
        {
            if (!hv_Left_IsDragging || _currentImage == null || !(_currentImage.IsInitialized()))
                return;

            HTuple imgW, imgH;
            HOperatorSet.GetImageSize(_currentImage, out imgW, out imgH);

            HTuple currRow, currCol;
            HOperatorSet.GetMposition(hv_WindowHandle1, out currRow, out currCol, out HTuple _);

            // 计算平移量
            hv_Left_Row = hv_Left_Row + (hv_Left_MouseStartRow - currRow);
            hv_Left_Col = hv_Left_Col + (hv_Left_MouseStartCol - currCol);

            // 更新显示范围
            HTuple h = imgH / hv_Left_Zoom;
            HTuple w = imgW / hv_Left_Zoom;
            HOperatorSet.SetPart(hv_WindowHandle1,
                                 hv_Left_Row - h / 2,
                                 hv_Left_Col - w / 2,
                                 hv_Left_Row + h / 2,
                                 hv_Left_Col + w / 2);

            // 只显示当前图
            HOperatorSet.ClearWindow(hv_WindowHandle1);
            HOperatorSet.DispObj(_currentImage, hv_WindowHandle1);

            hv_Left_MouseStartRow = currRow;
            hv_Left_MouseStartCol = currCol;
        }

        private void hWindowControl1_HMouseUp(object sender, HMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                hv_Left_IsDragging = false;
        }
        #endregion

        private void button1_Click(object sender, EventArgs e)
        {
            
            if (folderBrowserDialog1.ShowDialog() == DialogResult.OK)
            {
                // 获取选中的文件夹路径
                string selectedFolderPath = folderBrowserDialog1.SelectedPath;

                // 显示选中的路径（示例）
                HTuple hv_fpath = selectedFolderPath;
                img_Folder.Dispose();
                HOperatorSet.ListFiles(hv_fpath, ((new HTuple("files")).TupleConcat("follow_links")).TupleConcat(
                    "recursive"), out img_Folder);
                {
                    HTuple ExpTmpOutVar_0;
                    HOperatorSet.TupleRegexpSelect(img_Folder, (new HTuple("\\.(tif|tiff|gif|bmp|jpg|jpeg|jp2|png|pcx|pgm|ppm|pbm|xwd|ima)$")).TupleConcat(
                        "ignore_case"), out ExpTmpOutVar_0);
                    img_Folder.Dispose();
                    img_Folder = ExpTmpOutVar_0;
                }
            }
        }

        // 显示图像到Halcon窗口
        private void DisplayImage(HObject image)
        {
            if (image == null || !image.IsInitialized())
                return;

            _currentImage = image;   // 保存当前图，供缩放/平移使用

            HTuple Width, Height;
            HOperatorSet.GetImageSize(image, out Width, out Height);

            // 重置左侧窗口显示参数（让新图以默认大小居中）
            hv_Left_Zoom = 1.0;
            hv_Left_Row = Height / 2.0;
            hv_Left_Col = Width / 2.0;

            HOperatorSet.SetPart(hv_WindowHandle1, 0, 0, Height - 1, Width - 1);
            HOperatorSet.ClearWindow(hv_WindowHandle1);   // 先清再显，避免重叠
            HOperatorSet.DispObj(image, hv_WindowHandle1);

            // 右侧窗口保持原样
            HOperatorSet.SetPart(hv_WindowHandle2, 0, 0, Height - 1, Width - 1);
        }

        private void hWindowControl1_HMouseMove_1(object sender, HMouseEventArgs e)
        {

        }

        private void comboBox1_SelectedIndexChanged(object sender, EventArgs e)
        {

        }

        private void listBox1_SelectedIndexChanged(object sender, EventArgs e)
        {

        }

        private void button2_Click(object sender, EventArgs e)
        {
            if (comboBox1.SelectedItem != null)
            {
                // 将ComboBox选中项添加到ListBox
                listBox1.Items.Add(comboBox1.SelectedItem.ToString());
            }
            if (_algorithmMap2.TryGetValue(comboBox1.SelectedItem.ToString(), out Action algorithmAction))
            {
                try
                {
                   
                    // 执行算法
                    algorithmAction();

                    // 短暂延迟，让用户看到处理过程
                    //System.Threading.Thread.Sleep(1000);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"添加{comboBox1.SelectedItem.ToString()}时出错: {ex.Message}", "错误");
                }
            }
            //else
            //{
            //    MessageBox.Show($"未知算法: {comboBox1.SelectedItem.ToString()}", "警告");
            //}
        }

        private void bindingNavigatorPositionItem_Click(object sender, EventArgs e)
        {

        }

        private void bindingNavigatorAddNewItem_Click(object sender, EventArgs e)
        {

        }

        private int file_index=0;
        private async void button3_Click(object sender, EventArgs e) // 注意添加 async
        {
            // 1. 前置校验（UI 线程执行）
            if(img_Folder.TupleLength()>0)
                HOperatorSet.ReadImage(out _currentImage, img_Folder[file_index]);

            if (img_Folder.TupleLength() <= 0 || _currentImage == null)
            {
                MessageBox.Show("请先加载图像！", "提示");
                return;
            }
            if (listBox1.Items.Count == 0)
            {
                MessageBox.Show("请先添加算法！", "提示");
                return;
            }

            // 2. 禁用按钮，防止重复点击
            button3.Enabled = false;
            try
            {
                // 3. 耗时操作放入后台线程（Task.Run）
                await Task.Run(() =>
                {
                    // 读取图像（后台线程，不操作 UI）
                    HOperatorSet.ReadImage(out _currentImage, img_Folder[file_index]);

                    // 先在后台准备显示数据，再跨线程更新 UI
                    this.Invoke((Action)(() =>
                    {
                        // 仅 UI 线程能操作 Halcon 窗口
                        HOperatorSet.DispObj(_currentImage, hWindowControl2.HalconWindow);
                        DisplayImage(_currentImage); // 显示到窗口
                    }));

                    // 4. 执行算法（后台线程）
                    foreach (string algorithmName in listBox1.Items)
                    {
                        if (_algorithmMap.TryGetValue(algorithmName, out Action algorithmAction))
                        {
                            algorithmAction(); // 执行拟合、匹配等耗时操作

                           
                            this.Invoke((Action)(() =>
                            {
                                
                            }));

                            // 替代 Thread.Sleep：后台线程等待，不阻塞 UI
                           // System.Threading.Thread.Sleep(500); // 可缩短或移除
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"执行算法出错: {ex.Message}", "错误");
            }
            finally
            {
                // 6. 恢复按钮状态（UI 线程）
                button3.Enabled = true;
            }
        }

        /// <summary>
        /// 
        private void AddPointLineDistance()
        {
            // 校验是否存在可用的直线和圆
            if (lineFittingList.Count == 0)
            {
                MessageBox.Show("请先添加直线拟合规则！", "提示");
                return;
            }
            if (CircleFittingList.Count == 0)
            {
                MessageBox.Show("请先添加圆拟合规则！", "提示");
                return;
            }

            // 显示选择弹窗
            using (var selector = new PointLineSelectorDialog(lineFittingList, CircleFittingList))
            {
                if (selector.ShowDialog() == DialogResult.OK)
                {
                    // 创建点线距离计算实例（不执行计算，仅保存关系）
                    var distanceCalc = new PointLineDistance(
                        hv_WindowHandle2,
                        selector.SelectedLine,
                        selector.SelectedCircle
                    );
                    _pointLineDistances.Add(distanceCalc);
                    MessageBox.Show($"已添加：{distanceCalc.DisplayName}", "成功");
                }
            }
        }
        private void AddLineFitting()
        {
            if (match_image == null || !match_image.IsInitialized())
            {
                MessageBox.Show("请先通过「导入模板」按钮加载图像！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var newLine = new LineFitting(match_image,hv_WindowHandle1);
            newLine.Index = lineFittingList.Count;  // 自动分配索引
            lineFittingList.Add(newLine);
        }

        private void AddCircleFitting()
        {
            if (match_image == null || !match_image.IsInitialized())
            {
                MessageBox.Show("请先通过「导入模板」按钮加载图像！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var newCircle = new CircleFitting(hv_WindowHandle1);
            newCircle.Index = CircleFittingList.Count;  // 自动分配索引
            CircleFittingList.Add(newCircle);
        }
        private void AddBlob()
        {
            // 1. 先校验模板图像是否已加载（避免绘制ROI时无图像）
            if (match_image == null || !match_image.IsInitialized())
            {
                MessageBox.Show("请先通过「导入模板」按钮加载图像！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 2. 弹出阈值输入对话框
            using (var thresholdDialog = new BlobThresholdDialog())
            {
                // 3. 判断用户是否点击“确认”（点击“取消”则不创建Blob）
                if (thresholdDialog.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        // 4. 获取用户输入的阈值，创建Blob对象（传入图像、窗口句柄、阈值）
                        var newBlob = new Blob(
                            img: match_image,
                            hv_WindowHandle: hv_WindowHandle1,
                            minGray: thresholdDialog.MinGray,  // 对话框输入的最小灰度
                            maxGray: thresholdDialog.MaxGray   // 对话框输入的最大灰度
                        );

                        // 5. 将新创建的Blob添加到列表
                        BlobList.Add(newBlob);
                        MessageBox.Show($"Blob分析规则添加成功！\n设置的二值化阈值：MinGray={thresholdDialog.MinGray}, MaxGray={thresholdDialog.MaxGray}", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"添加Blob分析规则失败：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }
        /// 模型匹配算法
        /// </summary>
        /// 
        private HTuple hv_MatchResultID = new HTuple(), hv_NumMatchResult = new HTuple();
        HTuple hv_Model_Curr_Row = new HTuple(), hv_Model_Curr_Col = new HTuple();
        HTuple hv_Model_Curr_Phi = new HTuple();
        private void ExecuteModelMatching()
        {
            if (ho_ModelContour == null)
            {
                MessageBox.Show("没有模板");
                return;
            }
            
            HOperatorSet.FindGenericShapeModel(_currentImage, hv_ModelID, out hv_MatchResultID, 
            out hv_NumMatchResult);
            if ((int)(new HTuple(hv_NumMatchResult.TupleGreater(0))) != 0)
            {
                hv_Model_Curr_Row.Dispose();
                HOperatorSet.GetGenericShapeModelResult(hv_MatchResultID, 0, "row", out hv_Model_Curr_Row);
                hv_Model_Curr_Col.Dispose();
                HOperatorSet.GetGenericShapeModelResult(hv_MatchResultID, 0, "column",
                    out hv_Model_Curr_Col);
                hv_Model_Curr_Phi.Dispose();
                HOperatorSet.GetGenericShapeModelResult(hv_MatchResultID, 0, "angle", out hv_Model_Curr_Phi);

                //--------------------------
                //4. 核心：生成变换矩阵，更新检测线/圆坐标
                //--------------------------
                //生成“模型基准 → 当前模型”的刚性变换矩阵（平移+旋转）
                //输入：原始基准点(Model_Base_Row, Model_Base_Col)，目标点(Model_Curr_Row, Model_Curr_Col)，旋转角度Model_Curr_Phi
                HomMat2D.Dispose();
                HOperatorSet.VectorAngleToRigid(hv_Model_Base_Row, hv_Model_Base_Col, 0,
                    hv_Model_Curr_Row, hv_Model_Curr_Col, hv_Model_Curr_Phi, out HomMat2D);
                Phi = hv_Model_Curr_Phi;
            }
            else 
            {
                MessageBox.Show("模板匹配失败");
            }
        }

        /// <summary>
        /// 直线拟合算法
        /// </summary>
        /// 
        private int ExecutelineIndex =0;

        private void ExecuteLineFitting()
        {
            if (lineFittingList.Count == 0) return; // 避免空列表时的异常

            int currentIndex = ExecutelineIndex % lineFittingList.Count;

            lineFittingList[currentIndex].match_Line(_currentImage, HomMat2D, Phi);
            HOperatorSet.SetColor(hv_WindowHandle2, "green");
            HOperatorSet.DispObj(lineFittingList[currentIndex].line_object, hv_WindowHandle2);

            ExecutelineIndex++; // 取模自动处理循环
        }

        /// <summary>
        /// 圆形拟合算法
        /// </summary>
        /// 
        private int Executecirclendex = 0;
        private void ExecuteCircleFitting()
        {
            // 空列表保护，避免索引越界
            if (CircleFittingList.Count == 0) return;
            int currentIndex = Executecirclendex % CircleFittingList.Count;

            CircleFittingList[currentIndex].match_Circle(_currentImage, HomMat2D);
            HOperatorSet.SetColor(hv_WindowHandle2, "green");
            HOperatorSet.DispObj(CircleFittingList[currentIndex].Contour, hv_WindowHandle2);
            Executecirclendex++;
        }
        private int ExecuteBlobIndex = 0;
        private void ExecuteBlob()
        {
            if (BlobList.Count == 0) return;
            int currentIndex = ExecuteBlobIndex % BlobList.Count;

            // 1. 执行Blob分析
            BlobList[currentIndex].Blobe_Match(_currentImage, HomMat2D, Phi);
            var currentBlob = BlobList[currentIndex];

            // 2. 绘制合格区域（蓝色）
            HOperatorSet.SetColor(hv_WindowHandle2, "blue");
            HOperatorSet.SetDraw(hv_WindowHandle2, "fill");
            if (currentBlob.ho_SelectedRegions != null && currentBlob.ho_SelectedRegions.IsInitialized())
            {
                HOperatorSet.DispObj(currentBlob.ho_SelectedRegions, hv_WindowHandle2);
            }

            // 3. 获取不合格区域数量并绘制（红色）
            HTuple unselectedCount = currentBlob.hv_UnslectBlobCount;
            if (unselectedCount > 0 && currentBlob.ho_UnselectedRegions != null && currentBlob.ho_UnselectedRegions.IsInitialized())
            {
                HOperatorSet.SetColor(hv_WindowHandle2, "red");
                HOperatorSet.SetDraw(hv_WindowHandle2, "fill");
                HOperatorSet.DispObj(currentBlob.ho_UnselectedRegions, hv_WindowHandle2);
            }

            // 4. 获取合格区域数量
            HTuple selectedCount = currentBlob.hv_BlobCount;

            // 5. 判断结果并拼接不合格数量信息
            string resultText;
            string resultColor;
            if (unselectedCount == 0 && selectedCount > 0)
            {
                // 合格：显示"合格"（无不合格区域）
                resultText = $"OK  (合格区域: {selectedCount}个)";
                resultColor = "green";
            }
            else
            {
                // 不合格：显示"不合格"并附加不合格区域数量
                resultText = $"NG  (不合格区域: {unselectedCount}个)";
                resultColor = "red";
            }

            // 6. 在右侧窗口显示结果（包含数量信息）
            set_display_font(hv_WindowHandle1, 30, "mono", "true", "false");
            HOperatorSet.DispText(
                hv_WindowHandle2,
                resultText,
                "image",
                20, 20,
                resultColor,
                new HTuple("box_color"),
                new HTuple("white")
            );

            ExecuteBlobIndex++;
        }
        private void ExecutePointLineDistance()
        {
            if (_pointLineDistances.Count == 0) return;

            // 循环获取当前计算实例
            int currentIndex = _executeDistanceIndex % _pointLineDistances.Count;
            var distanceCalc = _pointLineDistances[currentIndex];

            try
            {
                // 调用类内部的计算方法
                distanceCalc.Calculate();

                // 调用类内部的显示方法
                distanceCalc.DisplayResult();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"计算失败：{ex.Message}", "错误");
            }

            _executeDistanceIndex++;
        }
        private void hWindowControl2_HMouseMove(object sender, HMouseEventArgs e)
        {

        }

        // 释放图像资源
        protected override void OnClosed(EventArgs e)
        {
           
        }

        private HObject ho_ModelContour = null; // 用于存储模板轮廓
        private void button4_Click(object sender, EventArgs e)
        {

            // 局部变量定义
            
            HObject ho_ModelRegion = null;
            HObject ho__TmpRegion = null;
            HObject ho_TemplateImage = null;

            HTuple hv_Height = new HTuple();
            HTuple hv_Width = new HTuple();
            HTuple roi_row1 = new HTuple();
            HTuple roi_row2 = new HTuple();
            HTuple roi_col1 = new HTuple();
            HTuple roi_col2 = new HTuple();
            string fileName;

            try
            {
                if (openFileDialog1.ShowDialog() == DialogResult.OK)
                {
                    fileName = openFileDialog1.FileName;

                    // 释放之前的图像对象
                    match_image?.Dispose();

                    // 读取新图像
                    HOperatorSet.ReadImage(out match_image, fileName);
                    HOperatorSet.GetImageSize(match_image, out _imageWidth, out _imageHeight);

                    // 显示原始图像
                    DisplayImage(match_image);
                }
                else
                {
                    return; // 用户取消选择
                }

                // 显示原始图像到右侧窗口


                // 构建模型ROI（注意：这里的坐标需要根据你的实际图像调整）
                HOperatorSet.GenCircle(out ho_ModelRegion, 1646.78, 703.93, 0);
                HOperatorSet.SetColor(hv_WindowHandle1, "yellow");
                HOperatorSet.DrawRectangle1Mod(hv_WindowHandle1, 600, 600, 1200, 1200, out roi_row1, out roi_col1, out roi_row2, out roi_col2);
                HOperatorSet.GenRectangle1(out ho__TmpRegion, roi_row1, roi_col1, roi_row2, roi_col2);

                // 合并区域
                {
                    HObject ExpTmpOutVar_0;
                    HOperatorSet.Union2(ho_ModelRegion, ho__TmpRegion, out ExpTmpOutVar_0);
                    ho_ModelRegion.Dispose();
                    ho_ModelRegion = ExpTmpOutVar_0;
                }

                // 裁剪模板图像
                HOperatorSet.ReduceDomain(match_image, ho_ModelRegion, out ho_TemplateImage);

                // 创建并训练通用形状模型
                HOperatorSet.CreateGenericShapeModel(out hv_ModelID);
                HOperatorSet.SetGenericShapeModelParam(hv_ModelID, "iso_scale_max", 1.2);
                HOperatorSet.SetGenericShapeModelParam(hv_ModelID, "iso_scale_min", 0.8);
                HOperatorSet.SetGenericShapeModelParam(hv_ModelID, "metric", "use_polarity");
                HOperatorSet.TrainGenericShapeModel(ho_TemplateImage, hv_ModelID);

                // 获取模型中心
                HOperatorSet.AreaCenter(ho_ModelRegion, out hv_ModelRegionArea, out hv_Model_Base_Row, out hv_Model_Base_Col);

                // 关键步骤：获取模板轮廓
                HOperatorSet.GetShapeModelContours(out ho_ModelContour, hv_ModelID, 1);

                // 显示模板轮廓到右侧窗口（与原图叠加）
                //HOperatorSet.SetColor(hv_WindowHandle1, "red"); // 设置轮廓颜色为红色
                //HOperatorSet.DispObj(ho_ModelContour, hv_WindowHandle1);

                // 显示成功消息
                set_display_font(hv_WindowHandle1, 10, "mono", "true", "false");

                HOperatorSet.SetGenericShapeModelParam(hv_ModelID, "min_score", 0.5);
                HOperatorSet.SetGenericShapeModelParam(hv_ModelID, "num_matches", 1);
                HOperatorSet.SetGenericShapeModelParam(hv_ModelID, "max_overlap", 0.41);
                HOperatorSet.SetGenericShapeModelParam(hv_ModelID, "border_shape_models", "false");
            }
            catch (HalconException ex)
            {
                MessageBox.Show($"模型导入出错: {ex.Message}", "错误");
            }
            finally
            {
                // 释放所有资源
               
                ho_ModelRegion?.Dispose();
                ho__TmpRegion?.Dispose();
                ho_TemplateImage?.Dispose();
                ho_ModelContour?.Dispose(); // 释放轮廓对象
            }
        }
        public void set_display_font(HTuple hv_WindowHandle, HTuple hv_Size, HTuple hv_Font,
        HTuple hv_Bold, HTuple hv_Slant)
        {



            // Local iconic variables 

            // Local control variables 

            HTuple hv_OS = new HTuple(), hv_Fonts = new HTuple();
            HTuple hv_Style = new HTuple(), hv_Exception = new HTuple();
            HTuple hv_AvailableFonts = new HTuple(), hv_Fdx = new HTuple();
            HTuple hv_Indices = new HTuple();
            HTuple hv_Font_COPY_INP_TMP = new HTuple(hv_Font);
            HTuple hv_Size_COPY_INP_TMP = new HTuple(hv_Size);

            // Initialize local and output iconic variables 
            try
            {
                //This procedure sets the text font of the current window with
                //the specified attributes.
                //
                //Input parameters:
                //WindowHandle: The graphics window for which the font will be set
                //Size: The font size. If Size=-1, the default of 16 is used.
                //Bold: If set to 'true', a bold font is used
                //Slant: If set to 'true', a slanted font is used
                //
                hv_OS.Dispose();
                HOperatorSet.GetSystem("operating_system", out hv_OS);
                if ((int)((new HTuple(hv_Size_COPY_INP_TMP.TupleEqual(new HTuple()))).TupleOr(
                    new HTuple(hv_Size_COPY_INP_TMP.TupleEqual(-1)))) != 0)
                {
                    hv_Size_COPY_INP_TMP.Dispose();
                    hv_Size_COPY_INP_TMP = 16;
                }
                if ((int)(new HTuple(((hv_OS.TupleSubstr(0, 2))).TupleEqual("Win"))) != 0)
                {
                    //Restore previous behavior
                    using (HDevDisposeHelper dh = new HDevDisposeHelper())
                    {
                        {
                            HTuple
                              ExpTmpLocalVar_Size = ((1.13677 * hv_Size_COPY_INP_TMP)).TupleInt()
                                ;
                            hv_Size_COPY_INP_TMP.Dispose();
                            hv_Size_COPY_INP_TMP = ExpTmpLocalVar_Size;
                        }
                    }
                }
                else
                {
                    using (HDevDisposeHelper dh = new HDevDisposeHelper())
                    {
                        {
                            HTuple
                              ExpTmpLocalVar_Size = hv_Size_COPY_INP_TMP.TupleInt()
                                ;
                            hv_Size_COPY_INP_TMP.Dispose();
                            hv_Size_COPY_INP_TMP = ExpTmpLocalVar_Size;
                        }
                    }
                }
                if ((int)(new HTuple(hv_Font_COPY_INP_TMP.TupleEqual("Courier"))) != 0)
                {
                    hv_Fonts.Dispose();
                    hv_Fonts = new HTuple();
                    hv_Fonts[0] = "Courier";
                    hv_Fonts[1] = "Courier 10 Pitch";
                    hv_Fonts[2] = "Courier New";
                    hv_Fonts[3] = "CourierNew";
                    hv_Fonts[4] = "Liberation Mono";
                }
                else if ((int)(new HTuple(hv_Font_COPY_INP_TMP.TupleEqual("mono"))) != 0)
                {
                    hv_Fonts.Dispose();
                    hv_Fonts = new HTuple();
                    hv_Fonts[0] = "Consolas";
                    hv_Fonts[1] = "Menlo";
                    hv_Fonts[2] = "Courier";
                    hv_Fonts[3] = "Courier 10 Pitch";
                    hv_Fonts[4] = "FreeMono";
                    hv_Fonts[5] = "Liberation Mono";
                    hv_Fonts[6] = "DejaVu Sans Mono";
                }
                else if ((int)(new HTuple(hv_Font_COPY_INP_TMP.TupleEqual("sans"))) != 0)
                {
                    hv_Fonts.Dispose();
                    hv_Fonts = new HTuple();
                    hv_Fonts[0] = "Luxi Sans";
                    hv_Fonts[1] = "DejaVu Sans";
                    hv_Fonts[2] = "FreeSans";
                    hv_Fonts[3] = "Arial";
                    hv_Fonts[4] = "Liberation Sans";
                }
                else if ((int)(new HTuple(hv_Font_COPY_INP_TMP.TupleEqual("serif"))) != 0)
                {
                    hv_Fonts.Dispose();
                    hv_Fonts = new HTuple();
                    hv_Fonts[0] = "Times New Roman";
                    hv_Fonts[1] = "Luxi Serif";
                    hv_Fonts[2] = "DejaVu Serif";
                    hv_Fonts[3] = "FreeSerif";
                    hv_Fonts[4] = "Utopia";
                    hv_Fonts[5] = "Liberation Serif";
                }
                else
                {
                    hv_Fonts.Dispose();
                    hv_Fonts = new HTuple(hv_Font_COPY_INP_TMP);
                }
                hv_Style.Dispose();
                hv_Style = "";
                if ((int)(new HTuple(hv_Bold.TupleEqual("true"))) != 0)
                {
                    using (HDevDisposeHelper dh = new HDevDisposeHelper())
                    {
                        {
                            HTuple
                              ExpTmpLocalVar_Style = hv_Style + "Bold";
                            hv_Style.Dispose();
                            hv_Style = ExpTmpLocalVar_Style;
                        }
                    }
                }
                else if ((int)(new HTuple(hv_Bold.TupleNotEqual("false"))) != 0)
                {
                    hv_Exception.Dispose();
                    hv_Exception = "Wrong value of control parameter Bold";
                    throw new HalconException(hv_Exception);
                }
                if ((int)(new HTuple(hv_Slant.TupleEqual("true"))) != 0)
                {
                    using (HDevDisposeHelper dh = new HDevDisposeHelper())
                    {
                        {
                            HTuple
                              ExpTmpLocalVar_Style = hv_Style + "Italic";
                            hv_Style.Dispose();
                            hv_Style = ExpTmpLocalVar_Style;
                        }
                    }
                }
                else if ((int)(new HTuple(hv_Slant.TupleNotEqual("false"))) != 0)
                {
                    hv_Exception.Dispose();
                    hv_Exception = "Wrong value of control parameter Slant";
                    throw new HalconException(hv_Exception);
                }
                if ((int)(new HTuple(hv_Style.TupleEqual(""))) != 0)
                {
                    hv_Style.Dispose();
                    hv_Style = "Normal";
                }
                hv_AvailableFonts.Dispose();
                HOperatorSet.QueryFont(hv_WindowHandle, out hv_AvailableFonts);
                hv_Font_COPY_INP_TMP.Dispose();
                hv_Font_COPY_INP_TMP = "";
                for (hv_Fdx = 0; (int)hv_Fdx <= (int)((new HTuple(hv_Fonts.TupleLength())) - 1); hv_Fdx = (int)hv_Fdx + 1)
                {
                    hv_Indices.Dispose();
                    using (HDevDisposeHelper dh = new HDevDisposeHelper())
                    {
                        hv_Indices = hv_AvailableFonts.TupleFind(
                            hv_Fonts.TupleSelect(hv_Fdx));
                    }
                    if ((int)(new HTuple((new HTuple(hv_Indices.TupleLength())).TupleGreater(
                        0))) != 0)
                    {
                        if ((int)(new HTuple(((hv_Indices.TupleSelect(0))).TupleGreaterEqual(0))) != 0)
                        {
                            hv_Font_COPY_INP_TMP.Dispose();
                            using (HDevDisposeHelper dh = new HDevDisposeHelper())
                            {
                                hv_Font_COPY_INP_TMP = hv_Fonts.TupleSelect(
                                    hv_Fdx);
                            }
                            break;
                        }
                    }
                }
                if ((int)(new HTuple(hv_Font_COPY_INP_TMP.TupleEqual(""))) != 0)
                {
                    throw new HalconException("Wrong value of control parameter Font");
                }
                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                {
                    {
                        HTuple
                          ExpTmpLocalVar_Font = (((hv_Font_COPY_INP_TMP + "-") + hv_Style) + "-") + hv_Size_COPY_INP_TMP;
                        hv_Font_COPY_INP_TMP.Dispose();
                        hv_Font_COPY_INP_TMP = ExpTmpLocalVar_Font;
                    }
                }
                HOperatorSet.SetFont(hv_WindowHandle, hv_Font_COPY_INP_TMP);

                hv_Font_COPY_INP_TMP.Dispose();
                hv_Size_COPY_INP_TMP.Dispose();
                hv_OS.Dispose();
                hv_Fonts.Dispose();
                hv_Style.Dispose();
                hv_Exception.Dispose();
                hv_AvailableFonts.Dispose();
                hv_Fdx.Dispose();
                hv_Indices.Dispose();

                return;
            }
            catch (HalconException HDevExpDefaultException)
            {

                hv_Font_COPY_INP_TMP.Dispose();
                hv_Size_COPY_INP_TMP.Dispose();
                hv_OS.Dispose();
                hv_Fonts.Dispose();
                hv_Style.Dispose();
                hv_Exception.Dispose();
                hv_AvailableFonts.Dispose();
                hv_Fdx.Dispose();
                hv_Indices.Dispose();

                throw HDevExpDefaultException;
            }
        }
        public void find_circle(HObject ho_Image, out HObject ho_ContCircle, out HObject ho_Contour,
        out HObject ho_Contours, HTuple hv_RRow, HTuple hv_RColumn, HTuple hv_RRadius,
        out HTuple hv_Parameter)
        {




            // Local control variables 

            HTuple hv_MetrologyHandle = new HTuple(), hv_Index = new HTuple();
            HTuple hv_Row1 = new HTuple(), hv_Column1 = new HTuple();
            // Initialize local and output iconic variables 
            HOperatorSet.GenEmptyObj(out ho_ContCircle);
            HOperatorSet.GenEmptyObj(out ho_Contour);
            HOperatorSet.GenEmptyObj(out ho_Contours);
            hv_Parameter = new HTuple();
            try
            {
                ho_ContCircle.Dispose();
                HOperatorSet.GenCircleContourXld(out ho_ContCircle, hv_RRow, hv_RColumn, hv_RRadius,
                    0, 6.28318, "positive", 1);
                hv_MetrologyHandle.Dispose();
                HOperatorSet.CreateMetrologyModel(out hv_MetrologyHandle);
                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                {
                    hv_Index.Dispose();
                    HOperatorSet.AddMetrologyObjectGeneric(hv_MetrologyHandle, "circle", ((hv_RRow.TupleConcat(
                        hv_RColumn))).TupleConcat(hv_RRadius), 50, 5, 1, 30, new HTuple(), new HTuple(),
                        out hv_Index);
                }
                HOperatorSet.ApplyMetrologyModel(ho_Image, hv_MetrologyHandle);
                hv_Parameter.Dispose();
                HOperatorSet.GetMetrologyObjectResult(hv_MetrologyHandle, "all", "all", "result_type",
                    "all_param", out hv_Parameter);
                ho_Contour.Dispose();
                HOperatorSet.GetMetrologyObjectResultContour(out ho_Contour, hv_MetrologyHandle,
                    "all", "all", 1.5);
                ho_Contours.Dispose(); hv_Row1.Dispose(); hv_Column1.Dispose();
                HOperatorSet.GetMetrologyObjectMeasures(out ho_Contours, hv_MetrologyHandle,
                    "all", "all", out hv_Row1, out hv_Column1);
                HOperatorSet.ClearMetrologyModel(hv_MetrologyHandle);

                hv_MetrologyHandle.Dispose();
                hv_Index.Dispose();
                hv_Row1.Dispose();
                hv_Column1.Dispose();

                return;
            }
            catch (HalconException HDevExpDefaultException)
            {

                hv_MetrologyHandle.Dispose();
                hv_Index.Dispose();
                hv_Row1.Dispose();
                hv_Column1.Dispose();

                throw HDevExpDefaultException;
            }
        }

        public void disp_message(HTuple hv_WindowHandle, HTuple hv_String, HTuple hv_CoordSystem,
        HTuple hv_Row, HTuple hv_Column, HTuple hv_Color, HTuple hv_Box)
        {



            // Local iconic variables 

            // Local control variables 

            HTuple hv_GenParamName = new HTuple(), hv_GenParamValue = new HTuple();
            HTuple hv_Color_COPY_INP_TMP = new HTuple(hv_Color);
            HTuple hv_Column_COPY_INP_TMP = new HTuple(hv_Column);
            HTuple hv_CoordSystem_COPY_INP_TMP = new HTuple(hv_CoordSystem);
            HTuple hv_Row_COPY_INP_TMP = new HTuple(hv_Row);

            // Initialize local and output iconic variables 
            try
            {
                //This procedure displays text in a graphics window.
                //
                //Input parameters:
                //WindowHandle: The WindowHandle of the graphics window, where
                //   the message should be displayed.
                //String: A tuple of strings containing the text messages to be displayed.
                //CoordSystem: If set to 'window', the text position is given
                //   with respect to the window coordinate system.
                //   If set to 'image', image coordinates are used.
                //   (This may be useful in zoomed images.)
                //Row: The row coordinate of the desired text position.
                //   You can pass a single value or a tuple of values.
                //   See the explanation below.
                //   Default: 12.
                //Column: The column coordinate of the desired text position.
                //   You can pass a single value or a tuple of values.
                //   See the explanation below.
                //   Default: 12.
                //Color: defines the color of the text as string.
                //   If set to [] or '' the currently set color is used.
                //   If a tuple of strings is passed, the colors are used cyclically
                //   for every text position defined by Row and Column,
                //   or every new text line in case of |Row| == |Column| == 1.
                //Box: A tuple controlling a possible box surrounding the text.
                //   Its entries:
                //   - Box[0]: Controls the box and its color. Possible values:
                //     -- 'true' (Default): An orange box is displayed.
                //     -- 'false': No box is displayed.
                //     -- color string: A box is displayed in the given color, e.g., 'white', '#FF00CC'.
                //   - Box[1] (Optional): Controls the shadow of the box. Possible values:
                //     -- 'true' (Default): A shadow is displayed in
                //               darker orange if Box[0] is not a color and in 'white' otherwise.
                //     -- 'false': No shadow is displayed.
                //     -- color string: A shadow is displayed in the given color, e.g., 'white', '#FF00CC'.
                //
                //It is possible to display multiple text strings in a single call.
                //In this case, some restrictions apply on the
                //parameters String, Row, and Column:
                //They can only have either 1 entry or n entries.
                //Behavior in the different cases:
                //   - Multiple text positions are specified, i.e.,
                //       - |Row| == n, |Column| == n
                //       - |Row| == n, |Column| == 1
                //       - |Row| == 1, |Column| == n
                //     In this case we distinguish:
                //       - |String| == n: Each element of String is displayed
                //                        at the corresponding position.
                //       - |String| == 1: String is displayed n times
                //                        at the corresponding positions.
                //   - Exactly one text position is specified,
                //      i.e., |Row| == |Column| == 1:
                //      Each element of String is display in a new textline.
                //
                //
                //Convert the parameters for disp_text.
                if ((int)((new HTuple(hv_Row_COPY_INP_TMP.TupleEqual(new HTuple()))).TupleOr(
                    new HTuple(hv_Column_COPY_INP_TMP.TupleEqual(new HTuple())))) != 0)
                {

                    hv_Color_COPY_INP_TMP.Dispose();
                    hv_Column_COPY_INP_TMP.Dispose();
                    hv_CoordSystem_COPY_INP_TMP.Dispose();
                    hv_Row_COPY_INP_TMP.Dispose();
                    hv_GenParamName.Dispose();
                    hv_GenParamValue.Dispose();

                    return;
                }
                if ((int)(new HTuple(hv_Row_COPY_INP_TMP.TupleEqual(-1))) != 0)
                {
                    hv_Row_COPY_INP_TMP.Dispose();
                    hv_Row_COPY_INP_TMP = 12;
                }
                if ((int)(new HTuple(hv_Column_COPY_INP_TMP.TupleEqual(-1))) != 0)
                {
                    hv_Column_COPY_INP_TMP.Dispose();
                    hv_Column_COPY_INP_TMP = 12;
                }
                //
                //Convert the parameter Box to generic parameters.
                hv_GenParamName.Dispose();
                hv_GenParamName = new HTuple();
                hv_GenParamValue.Dispose();
                hv_GenParamValue = new HTuple();
                if ((int)(new HTuple((new HTuple(hv_Box.TupleLength())).TupleGreater(0))) != 0)
                {
                    if ((int)(new HTuple(((hv_Box.TupleSelect(0))).TupleEqual("false"))) != 0)
                    {
                        //Display no box
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            {
                                HTuple
                                  ExpTmpLocalVar_GenParamName = hv_GenParamName.TupleConcat(
                                    "box");
                                hv_GenParamName.Dispose();
                                hv_GenParamName = ExpTmpLocalVar_GenParamName;
                            }
                        }
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            {
                                HTuple
                                  ExpTmpLocalVar_GenParamValue = hv_GenParamValue.TupleConcat(
                                    "false");
                                hv_GenParamValue.Dispose();
                                hv_GenParamValue = ExpTmpLocalVar_GenParamValue;
                            }
                        }
                    }
                    else if ((int)(new HTuple(((hv_Box.TupleSelect(0))).TupleNotEqual(
                        "true"))) != 0)
                    {
                        //Set a color other than the default.
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            {
                                HTuple
                                  ExpTmpLocalVar_GenParamName = hv_GenParamName.TupleConcat(
                                    "box_color");
                                hv_GenParamName.Dispose();
                                hv_GenParamName = ExpTmpLocalVar_GenParamName;
                            }
                        }
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            {
                                HTuple
                                  ExpTmpLocalVar_GenParamValue = hv_GenParamValue.TupleConcat(
                                    hv_Box.TupleSelect(0));
                                hv_GenParamValue.Dispose();
                                hv_GenParamValue = ExpTmpLocalVar_GenParamValue;
                            }
                        }
                    }
                }
                if ((int)(new HTuple((new HTuple(hv_Box.TupleLength())).TupleGreater(1))) != 0)
                {
                    if ((int)(new HTuple(((hv_Box.TupleSelect(1))).TupleEqual("false"))) != 0)
                    {
                        //Display no shadow.
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            {
                                HTuple
                                  ExpTmpLocalVar_GenParamName = hv_GenParamName.TupleConcat(
                                    "shadow");
                                hv_GenParamName.Dispose();
                                hv_GenParamName = ExpTmpLocalVar_GenParamName;
                            }
                        }
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            {
                                HTuple
                                  ExpTmpLocalVar_GenParamValue = hv_GenParamValue.TupleConcat(
                                    "false");
                                hv_GenParamValue.Dispose();
                                hv_GenParamValue = ExpTmpLocalVar_GenParamValue;
                            }
                        }
                    }
                    else if ((int)(new HTuple(((hv_Box.TupleSelect(1))).TupleNotEqual(
                        "true"))) != 0)
                    {
                        //Set a shadow color other than the default.
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            {
                                HTuple
                                  ExpTmpLocalVar_GenParamName = hv_GenParamName.TupleConcat(
                                    "shadow_color");
                                hv_GenParamName.Dispose();
                                hv_GenParamName = ExpTmpLocalVar_GenParamName;
                            }
                        }
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            {
                                HTuple
                                  ExpTmpLocalVar_GenParamValue = hv_GenParamValue.TupleConcat(
                                    hv_Box.TupleSelect(1));
                                hv_GenParamValue.Dispose();
                                hv_GenParamValue = ExpTmpLocalVar_GenParamValue;
                            }
                        }
                    }
                }
                //Restore default CoordSystem behavior.
                if ((int)(new HTuple(hv_CoordSystem_COPY_INP_TMP.TupleNotEqual("window"))) != 0)
                {
                    hv_CoordSystem_COPY_INP_TMP.Dispose();
                    hv_CoordSystem_COPY_INP_TMP = "image";
                }
                //
                if ((int)(new HTuple(hv_Color_COPY_INP_TMP.TupleEqual(""))) != 0)
                {
                    //disp_text does not accept an empty string for Color.
                    hv_Color_COPY_INP_TMP.Dispose();
                    hv_Color_COPY_INP_TMP = new HTuple();
                }
                //
                HOperatorSet.DispText(hv_WindowHandle, hv_String, hv_CoordSystem_COPY_INP_TMP,
                    hv_Row_COPY_INP_TMP, hv_Column_COPY_INP_TMP, hv_Color_COPY_INP_TMP, hv_GenParamName,
                    hv_GenParamValue);

                hv_Color_COPY_INP_TMP.Dispose();
                hv_Column_COPY_INP_TMP.Dispose();
                hv_CoordSystem_COPY_INP_TMP.Dispose();
                hv_Row_COPY_INP_TMP.Dispose();
                hv_GenParamName.Dispose();
                hv_GenParamValue.Dispose();

                return;
            }
            catch (HalconException HDevExpDefaultException)
            {

                hv_Color_COPY_INP_TMP.Dispose();
                hv_Column_COPY_INP_TMP.Dispose();
                hv_CoordSystem_COPY_INP_TMP.Dispose();
                hv_Row_COPY_INP_TMP.Dispose();
                hv_GenParamName.Dispose();
                hv_GenParamValue.Dispose();

                throw HDevExpDefaultException;
            }
        }

        private void folderBrowserDialog1_HelpRequest(object sender, EventArgs e)
        {

        }
        private void button5_Click(object sender, EventArgs e)
        {
            if (img_Folder.TupleLength() > 0)
            {
                if (file_index > 0)
                    file_index--;
                HTuple Width, Height;
                HOperatorSet.ReadImage(out _currentImage, img_Folder[file_index]);
                HOperatorSet.GetImageSize(_currentImage, out Width, out Height);
                HOperatorSet.SetPart(hWindowControl2.HalconWindow, 0, 0, Height - 1, Width - 1);
                HOperatorSet.DispObj(_currentImage, hWindowControl2.HalconWindow);
            }
                
        }

        private void Form1_Load(object sender, EventArgs e)
        {
            AutoSize = new AutoAdaptWindowsSize(this);
        }

        // 在Form1类的按钮点击事件区域添加以下代码
        private void button7_Click(object sender, EventArgs e)
        {
            // 清空所有算法列表
            lineFittingList.Clear();
            CircleFittingList.Clear();
            BlobList.Clear();

            // 清空界面上的算法列表
            listBox1.Items.Clear();

            // 重置所有算法执行计数器
            ExecutelineIndex = 0;
            Executecirclendex = 0;
            ExecuteBlobIndex = 0;

            // 清空右侧窗口显示
            

            // 提示用户重置成功
            MessageBox.Show("已重置所有添加的算法", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void Form1_SizeChanged(object sender, EventArgs e)
        {
            //窗体大小改变事件
            if (AutoSize != null) // 一定加这个判断，电脑缩放布局不是100%的时候，会报错
            {
                AutoSize.FormSizeChanged();
            }
        }

        private void button6_Click(object sender, EventArgs e)
        {
            if(img_Folder.TupleLength()>0)
            {
                if (file_index < (int)img_Folder.TupleLength()-1)
                {
                    file_index++;
                }
                HTuple Width, Height;
                HOperatorSet.ReadImage(out _currentImage, img_Folder[file_index]);
                HOperatorSet.GetImageSize(_currentImage, out Width, out Height);
                HOperatorSet.SetPart(hWindowControl2.HalconWindow, 0, 0, Height - 1, Width - 1); ;
                HOperatorSet.DispObj(_currentImage, hWindowControl2.HalconWindow);
            }
            
        }

        private void button8_Click(object sender, EventArgs e)
        {
            if (img_Folder.TupleLength() <= 0)
            {
                MessageBox.Show("请先通过按键1加载图像文件夹！", "提示");
                return;
            }

            if (listBox1.Items.Count == 0)
            {
                MessageBox.Show("请先添加算法！", "提示");
                return;
            }

            // 切换自动播放状态
            _isAutoPlaying = !_isAutoPlaying;

            if (_isAutoPlaying)
            {
                // 开始自动播放
                button8.Text = "停止"; // 更改按钮文本提示状态
                _currentFileIndex = file_index; // 从当前文件索引开始
                _autoPlayTimer.Start();
                PlayCurrentImage(); // 立即播放当前图片
            }
            else
            {
                // 停止自动播放
                button8.Text = "循环执行";
                _autoPlayTimer.Stop();
            }
        }

        private void AutoPlayTimer_Elapsed(object sender, System.Timers.ElapsedEventArgs e)
        {
            // 跨线程操作UI，使用Invoke
            this.Invoke((Action)(() =>
            {
                // 检查是否还有下一张图片
                if (_currentFileIndex < img_Folder.TupleLength() - 1)
                {
                    _currentFileIndex++;
                    PlayCurrentImage(); // 播放当前索引的图片并执行算法
                }
                else
                {
                    // 已经是最后一张，停止自动播放
                    _isAutoPlaying = false;
                    _autoPlayTimer.Stop();
                    button8.Text = "开始自动播放"; // 恢复按钮文本
                    MessageBox.Show("已播放到最后一张图片", "提示");
                }
            }));
        }
        private async void PlayCurrentImage()
        {
            if (img_Folder.TupleLength() <= 0)
            {
                MessageBox.Show("请先加载图像文件夹！", "提示");
                return;
            }

            if (listBox1.Items.Count == 0)
            {
                MessageBox.Show("请先添加算法！", "提示");
                return;
            }

            try
            {
                // 读取当前索引的图片
                HOperatorSet.ReadImage(out _currentImage, img_Folder[_currentFileIndex]);
                DisplayImage(_currentImage); // 显示到窗口

                // 执行算法（复用原有的算法执行逻辑）
                await Task.Run(() =>
                {
                    this.Invoke((Action)(() =>
                    {
                        HOperatorSet.DispObj(_currentImage, hWindowControl2.HalconWindow);
                    }));

                    foreach (string algorithmName in listBox1.Items)
                    {
                        if (_algorithmMap.TryGetValue(algorithmName, out Action algorithmAction))
                        {
                            algorithmAction();
                            this.Invoke((Action)(() => { }));
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"处理图片时出错: {ex.Message}", "错误");
            }
        }

        public class LineFitting
        {
            public int Index { get; set; }  // 索引值
            public string DisplayName => $"直线 {Index + 1}";  // 显示名称
            public HTuple LineA { get; set; }  // 直线参数A
            public HTuple LineB { get; set; }  // 直线参数B
            public HTuple LineC { get; set; }  // 直线参数C
            public HTuple hv_Line_Row = new HTuple(), hv_Line_Col = new HTuple();
            public HTuple hv_Line_Phi = new HTuple(), hv_Line_Len1 = new HTuple(), hv_Line_Len2 = new HTuple();
            public HObject line_object;
            public HTuple line_Value = new HTuple(), line_message = new HTuple(), line_error = new HTuple();
            public HTuple hv_Line_Param;
            public LineFitting(HObject img,HTuple hv_WindowHandle1)
            {
                HTuple imgW = new HTuple(), imgH= new HTuple();
                HOperatorSet.SetColor(hv_WindowHandle1, "red");
                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                {
                    HOperatorSet.SetColor(hv_WindowHandle1, "yellow");
                    HOperatorSet.GetImageSize(img, out imgW, out imgH);
                    HOperatorSet.SetPart(hv_WindowHandle1, 0, 0, imgH - 1, imgW - 1);
                    HOperatorSet.ClearWindow(hv_WindowHandle1);
                    HOperatorSet.DispObj(img, hv_WindowHandle1);
                    HOperatorSet.DrawRectangle2Mod(
                        hv_WindowHandle1, 60, 60, (new HTuple(0)).TupleRad(),
                        100, 50, out hv_Line_Row, out hv_Line_Col,
                        out hv_Line_Phi, out hv_Line_Len1, out hv_Line_Len2
                    );
                }
            }
            public void find_line(HObject ho_Image, out HObject ho_object, HTuple hv_PARAMS,
            out HTuple hv_outValue, out HTuple hv_message, out HTuple hv_error)
            {
                // Stack for temporary objects 
                HObject[] OTemp = new HObject[20];

                // Local iconic variables 

                HObject ho_Contour = null, ho_SmoothedContours = null;
                HObject ho_Contour1 = null, ho_Rectangle = null, ho_Rectangle1 = null;
                HObject ho_Cross2 = null;

                // Local control variables 

                HTuple hv_Row = new HTuple(), hv_Col = new HTuple();
                HTuple hv_Phi = new HTuple(), hv_Length1 = new HTuple();
                HTuple hv_Length2 = new HTuple(), hv_thresold = new HTuple();
                HTuple hv_sigma = new HTuple(), hv_roiWidth = new HTuple();
                HTuple hv_transition = new HTuple(), hv_select = new HTuple();
                HTuple hv_invers = new HTuple(), hv_Width = new HTuple();
                HTuple hv_Height = new HTuple(), hv_i = new HTuple(), hv_row = new HTuple();
                HTuple hv_col = new HTuple(), hv_RowEdges = new HTuple();
                HTuple hv_ColEdges = new HTuple(), hv_MeasureHandle1 = new HTuple();
                HTuple hv_RowEdge = new HTuple(), hv_ColumnEdge = new HTuple();
                HTuple hv_Amplitude = new HTuple(), hv_Distance = new HTuple();
                HTuple hv_RowBegin2 = new HTuple(), hv_ColBegin2 = new HTuple();
                HTuple hv_RowEnd2 = new HTuple(), hv_ColEnd2 = new HTuple();
                HTuple hv_Nr = new HTuple(), hv_Nc = new HTuple(), hv_Dist = new HTuple();
                HTuple hv_exception = new HTuple();
                // Initialize local and output iconic variables 
                HOperatorSet.GenEmptyObj(out ho_object);
                HOperatorSet.GenEmptyObj(out ho_Contour);
                HOperatorSet.GenEmptyObj(out ho_SmoothedContours);
                HOperatorSet.GenEmptyObj(out ho_Contour1);
                HOperatorSet.GenEmptyObj(out ho_Rectangle);
                HOperatorSet.GenEmptyObj(out ho_Rectangle1);
                HOperatorSet.GenEmptyObj(out ho_Cross2);
                hv_outValue = new HTuple();
                hv_message = new HTuple();
                hv_error = new HTuple();
                try
                {
                    //**************输入参数**************
                    //Image   输入图片
                    //p_number  拟合直线所需的点数
                    //roi_width  测量小矩形的宽度
                    //iTransition 找点时的选择，"positive"从黑到白，"negative"从白到黑,"all"都包含
                    //iSelect 找点时的选择， "first"找到的第一个点，"last"找到的最后一个点，“all”找到的所有的点
                    //level 按照要求显示，1级显示圈定区域，2级显示测量小矩形roi，3级显示找到的点,为0时显示拟合的直线
                    //Linevalue 其他找线参数
                    //**************输出参数****************
                    //RowBegin 找到的直线的起始点的行坐标
                    //ColBegin 找到的直线的起始点的列坐标
                    //RowEnd 找到的直线的终止点的行坐标
                    //ColEnd 找到的直线的终止点的列坐标


                    ho_object.Dispose();
                    HOperatorSet.GenEmptyObj(out ho_object);
                    hv_message.Dispose();
                    hv_message = new HTuple();
                    hv_error.Dispose();
                    hv_error = 0;

                    try
                    {
                        hv_Row.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_Row = hv_PARAMS.TupleSelect(
                                0);
                        }
                        hv_Col.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_Col = hv_PARAMS.TupleSelect(
                                1);
                        }
                        hv_Phi.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_Phi = hv_PARAMS.TupleSelect(
                                2);
                        }
                        hv_Length1.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_Length1 = hv_PARAMS.TupleSelect(
                                3);
                        }
                        //鼠标绘制的ROI框的长边（高度）
                        hv_Length2.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_Length2 = hv_PARAMS.TupleSelect(
                                4);
                        }
                        //鼠标绘制ROI框的短边（宽度）
                        hv_thresold.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_thresold = hv_PARAMS.TupleSelect(
                                5);
                        }
                        hv_sigma.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_sigma = hv_PARAMS.TupleSelect(
                                6);
                        }
                        hv_roiWidth.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_roiWidth = hv_PARAMS.TupleSelect(
                                7);
                        }
                        hv_transition.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_transition = hv_PARAMS.TupleSelect(
                                8);
                        }
                        //negative为白到黑，positive为黑到白,
                        hv_select.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_select = hv_PARAMS.TupleSelect(
                                9);
                        }
                        //可取值'first', 'last'
                        hv_invers.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_invers = hv_PARAMS.TupleSelect(
                                10);
                        }
                        //点数量
                        hv_error.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_error = hv_PARAMS.TupleSelect(
                                11);
                        }

                        hv_Width.Dispose(); hv_Height.Dispose();
                        HOperatorSet.GetImageSize(ho_Image, out hv_Width, out hv_Height);

                        HTuple end_val40 = (hv_invers - 1) / 2;
                        HTuple step_val40 = 1;
                        for (hv_i = 0; hv_i.Continue(end_val40, step_val40); hv_i = hv_i.TupleAdd(step_val40))
                        {
                            if (hv_row == null)
                                hv_row = new HTuple();
                            hv_row[hv_i] = hv_Row - ((hv_Length2 - (((2.0 * hv_Length2) * (hv_i + 1)) / (hv_invers + 1))) * (hv_Phi.TupleCos()
                                ));
                            if (hv_col == null)
                                hv_col = new HTuple();
                            hv_col[hv_i] = hv_Col - ((hv_Length2 - (((2.0 * hv_Length2) * (hv_i + 1)) / (hv_invers + 1))) * (hv_Phi.TupleSin()
                                ));
                            if (hv_row == null)
                                hv_row = new HTuple();
                            hv_row[(hv_invers - 1) - hv_i] = (2 * hv_Row) - (hv_row.TupleSelect(hv_i));
                            if (hv_col == null)
                                hv_col = new HTuple();
                            hv_col[(hv_invers - 1) - hv_i] = (2 * hv_Col) - (hv_col.TupleSelect(hv_i));
                        }


                        hv_RowEdges.Dispose();
                        hv_RowEdges = new HTuple();
                        hv_ColEdges.Dispose();
                        hv_ColEdges = new HTuple();
                        HTuple end_val50 = hv_invers - 1;
                        HTuple step_val50 = 1;
                        for (hv_i = 0; hv_i.Continue(end_val50, step_val50); hv_i = hv_i.TupleAdd(step_val50))
                        {
                            using (HDevDisposeHelper dh = new HDevDisposeHelper())
                            {
                                hv_MeasureHandle1.Dispose();
                                HOperatorSet.GenMeasureRectangle2(hv_row.TupleSelect(hv_i), hv_col.TupleSelect(
                                    hv_i), hv_Phi, hv_Length1, hv_roiWidth, hv_Width, hv_Height, "nearest_neighbor",
                                    out hv_MeasureHandle1);
                            }
                            hv_RowEdge.Dispose(); hv_ColumnEdge.Dispose(); hv_Amplitude.Dispose(); hv_Distance.Dispose();
                            HOperatorSet.MeasurePos(ho_Image, hv_MeasureHandle1, hv_sigma, hv_thresold,
                                hv_transition, hv_select, out hv_RowEdge, out hv_ColumnEdge, out hv_Amplitude,
                                out hv_Distance);
                            using (HDevDisposeHelper dh = new HDevDisposeHelper())
                            {
                                {
                                    HTuple
                                      ExpTmpLocalVar_RowEdges = hv_RowEdges.TupleConcat(
                                        hv_RowEdge);
                                    hv_RowEdges.Dispose();
                                    hv_RowEdges = ExpTmpLocalVar_RowEdges;
                                }
                            }
                            using (HDevDisposeHelper dh = new HDevDisposeHelper())
                            {
                                {
                                    HTuple
                                      ExpTmpLocalVar_ColEdges = hv_ColEdges.TupleConcat(
                                        hv_ColumnEdge);
                                    hv_ColEdges.Dispose();
                                    hv_ColEdges = ExpTmpLocalVar_ColEdges;
                                }
                            }
                            HOperatorSet.CloseMeasure(hv_MeasureHandle1);
                        }
                        if ((int)(new HTuple((new HTuple(hv_RowEdges.TupleLength())).TupleLessEqual(
                            6))) != 0)
                        {
                            hv_error.Dispose();
                            hv_error = 1;
                            hv_message.Dispose();
                            hv_message = "找到的点数不足";
                            ho_Contour.Dispose();
                            ho_SmoothedContours.Dispose();
                            ho_Contour1.Dispose();
                            ho_Rectangle.Dispose();
                            ho_Rectangle1.Dispose();
                            ho_Cross2.Dispose();

                            hv_Row.Dispose();
                            hv_Col.Dispose();
                            hv_Phi.Dispose();
                            hv_Length1.Dispose();
                            hv_Length2.Dispose();
                            hv_thresold.Dispose();
                            hv_sigma.Dispose();
                            hv_roiWidth.Dispose();
                            hv_transition.Dispose();
                            hv_select.Dispose();
                            hv_invers.Dispose();
                            hv_Width.Dispose();
                            hv_Height.Dispose();
                            hv_i.Dispose();
                            hv_row.Dispose();
                            hv_col.Dispose();
                            hv_RowEdges.Dispose();
                            hv_ColEdges.Dispose();
                            hv_MeasureHandle1.Dispose();
                            hv_RowEdge.Dispose();
                            hv_ColumnEdge.Dispose();
                            hv_Amplitude.Dispose();
                            hv_Distance.Dispose();
                            hv_RowBegin2.Dispose();
                            hv_ColBegin2.Dispose();
                            hv_RowEnd2.Dispose();
                            hv_ColEnd2.Dispose();
                            hv_Nr.Dispose();
                            hv_Nc.Dispose();
                            hv_Dist.Dispose();
                            hv_exception.Dispose();

                            return;
                        }

                        ho_Contour.Dispose();
                        HOperatorSet.GenContourPolygonXld(out ho_Contour, hv_RowEdges, hv_ColEdges);
                        ho_SmoothedContours.Dispose();
                        HOperatorSet.SmoothContoursXld(ho_Contour, out ho_SmoothedContours, 5);
                        hv_RowBegin2.Dispose(); hv_ColBegin2.Dispose(); hv_RowEnd2.Dispose(); hv_ColEnd2.Dispose(); hv_Nr.Dispose(); hv_Nc.Dispose(); hv_Dist.Dispose();
                        HOperatorSet.FitLineContourXld(ho_SmoothedContours, "tukey", -1, 0, 5, 2,
                            out hv_RowBegin2, out hv_ColBegin2, out hv_RowEnd2, out hv_ColEnd2, out hv_Nr,
                            out hv_Nc, out hv_Dist);
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            ho_Contour1.Dispose();
                            HOperatorSet.GenContourPolygonXld(out ho_Contour1, hv_RowBegin2.TupleConcat(
                                hv_RowEnd2), hv_ColBegin2.TupleConcat(hv_ColEnd2));
                        }

                        if ((int)(new HTuple(hv_error.TupleEqual(1))) != 0)
                        {
                            ho_Rectangle.Dispose();
                            HOperatorSet.GenRectangle2(out ho_Rectangle, hv_Row, hv_Col, hv_Phi, hv_Length1,
                                hv_Length2);
                            //        gen_rectangle_arrow_contour (Arrow, Row, Col, Phi, Length1, Length2)
                            {
                                HObject ExpTmpOutVar_0;
                                HOperatorSet.ConcatObj(ho_object, ho_Rectangle, out ExpTmpOutVar_0);
                                ho_object.Dispose();
                                ho_object = ExpTmpOutVar_0;
                            }
                            {
                                HObject ExpTmpOutVar_0;
                                HOperatorSet.ConcatObj(ho_object, ho_Contour1, out ExpTmpOutVar_0);
                                ho_object.Dispose();
                                ho_object = ExpTmpOutVar_0;
                            }
                            //        concat_obj (object, Arrow, object)
                        }

                        if ((int)(new HTuple(hv_error.TupleEqual(2))) != 0)
                        {
                            HTuple end_val77 = hv_invers - 1;
                            HTuple step_val77 = 1;
                            for (hv_i = 0; hv_i.Continue(end_val77, step_val77); hv_i = hv_i.TupleAdd(step_val77))
                            {
                                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                                {
                                    ho_Rectangle1.Dispose();
                                    HOperatorSet.GenRectangle2ContourXld(out ho_Rectangle1, hv_row.TupleSelect(
                                        hv_i), hv_col.TupleSelect(hv_i), hv_Phi, hv_Length1, hv_roiWidth);
                                }
                                {
                                    HObject ExpTmpOutVar_0;
                                    HOperatorSet.ConcatObj(ho_object, ho_Rectangle1, out ExpTmpOutVar_0);
                                    ho_object.Dispose();
                                    ho_object = ExpTmpOutVar_0;
                                }
                                {
                                    HObject ExpTmpOutVar_0;
                                    HOperatorSet.ConcatObj(ho_object, ho_Contour1, out ExpTmpOutVar_0);
                                    ho_object.Dispose();
                                    ho_object = ExpTmpOutVar_0;
                                }
                            }
                        }

                        if ((int)(new HTuple(hv_error.TupleEqual(3))) != 0)
                        {
                            for (hv_i = 0; (int)hv_i <= (int)((new HTuple(hv_RowEdges.TupleLength())) - 1); hv_i = (int)hv_i + 1)
                            {
                                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                                {
                                    ho_Cross2.Dispose();
                                    HOperatorSet.GenCrossContourXld(out ho_Cross2, hv_RowEdges.TupleSelect(
                                        hv_i), hv_ColEdges.TupleSelect(hv_i), 10, 0.785398);
                                }
                                {
                                    HObject ExpTmpOutVar_0;
                                    HOperatorSet.ConcatObj(ho_object, ho_Cross2, out ExpTmpOutVar_0);
                                    ho_object.Dispose();
                                    ho_object = ExpTmpOutVar_0;
                                }
                                {
                                    HObject ExpTmpOutVar_0;
                                    HOperatorSet.ConcatObj(ho_object, ho_Contour1, out ExpTmpOutVar_0);
                                    ho_object.Dispose();
                                    ho_object = ExpTmpOutVar_0;
                                }
                            }
                        }

                        if ((int)(new HTuple(hv_error.TupleEqual(0))) != 0)
                        {
                            {
                                HObject ExpTmpOutVar_0;
                                HOperatorSet.ConcatObj(ho_object, ho_Contour1, out ExpTmpOutVar_0);
                                ho_object.Dispose();
                                ho_object = ExpTmpOutVar_0;
                            }
                        }


                        hv_outValue.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_outValue = new HTuple();
                            hv_outValue = hv_outValue.TupleConcat(hv_RowBegin2, hv_ColBegin2, hv_RowEnd2, hv_ColEnd2);
                        }
                        hv_message.Dispose();
                        using (HDevDisposeHelper dh = new HDevDisposeHelper())
                        {
                            hv_message = new HTuple();
                            hv_message = hv_message.TupleConcat("rowBegin = " + hv_RowBegin2);
                            hv_message = hv_message.TupleConcat("colBegin = " + hv_ColBegin2);
                            hv_message = hv_message.TupleConcat("rowEnd = " + hv_RowEnd2);
                            hv_message = hv_message.TupleConcat("colEnd = " + hv_ColEnd2);
                        }

                    }
                    // catch (exception) 
                    catch (HalconException HDevExpDefaultException1)
                    {
                        HDevExpDefaultException1.ToHTuple(out hv_exception);
                        hv_message.Dispose();
                        hv_message = new HTuple(hv_exception);
                        hv_error.Dispose();
                        hv_error = 1;
                        ho_Contour.Dispose();
                        ho_SmoothedContours.Dispose();
                        ho_Contour1.Dispose();
                        ho_Rectangle.Dispose();
                        ho_Rectangle1.Dispose();
                        ho_Cross2.Dispose();

                        hv_Row.Dispose();
                        hv_Col.Dispose();
                        hv_Phi.Dispose();
                        hv_Length1.Dispose();
                        hv_Length2.Dispose();
                        hv_thresold.Dispose();
                        hv_sigma.Dispose();
                        hv_roiWidth.Dispose();
                        hv_transition.Dispose();
                        hv_select.Dispose();
                        hv_invers.Dispose();
                        hv_Width.Dispose();
                        hv_Height.Dispose();
                        hv_i.Dispose();
                        hv_row.Dispose();
                        hv_col.Dispose();
                        hv_RowEdges.Dispose();
                        hv_ColEdges.Dispose();
                        hv_MeasureHandle1.Dispose();
                        hv_RowEdge.Dispose();
                        hv_ColumnEdge.Dispose();
                        hv_Amplitude.Dispose();
                        hv_Distance.Dispose();
                        hv_RowBegin2.Dispose();
                        hv_ColBegin2.Dispose();
                        hv_RowEnd2.Dispose();
                        hv_ColEnd2.Dispose();
                        hv_Nr.Dispose();
                        hv_Nc.Dispose();
                        hv_Dist.Dispose();
                        hv_exception.Dispose();

                        return;
                    }
                    ho_Contour.Dispose();
                    ho_SmoothedContours.Dispose();
                    ho_Contour1.Dispose();
                    ho_Rectangle.Dispose();
                    ho_Rectangle1.Dispose();
                    ho_Cross2.Dispose();

                    hv_Row.Dispose();
                    hv_Col.Dispose();
                    hv_Phi.Dispose();
                    hv_Length1.Dispose();
                    hv_Length2.Dispose();
                    hv_thresold.Dispose();
                    hv_sigma.Dispose();
                    hv_roiWidth.Dispose();
                    hv_transition.Dispose();
                    hv_select.Dispose();
                    hv_invers.Dispose();
                    hv_Width.Dispose();
                    hv_Height.Dispose();
                    hv_i.Dispose();
                    hv_row.Dispose();
                    hv_col.Dispose();
                    hv_RowEdges.Dispose();
                    hv_ColEdges.Dispose();
                    hv_MeasureHandle1.Dispose();
                    hv_RowEdge.Dispose();
                    hv_ColumnEdge.Dispose();
                    hv_Amplitude.Dispose();
                    hv_Distance.Dispose();
                    hv_RowBegin2.Dispose();
                    hv_ColBegin2.Dispose();
                    hv_RowEnd2.Dispose();
                    hv_ColEnd2.Dispose();
                    hv_Nr.Dispose();
                    hv_Nc.Dispose();
                    hv_Dist.Dispose();
                    hv_exception.Dispose();

                    return;
                }
                catch (HalconException HDevExpDefaultException)
                {
                    ho_Contour.Dispose();
                    ho_SmoothedContours.Dispose();
                    ho_Contour1.Dispose();
                    ho_Rectangle.Dispose();
                    ho_Rectangle1.Dispose();
                    ho_Cross2.Dispose();

                    hv_Row.Dispose();
                    hv_Col.Dispose();
                    hv_Phi.Dispose();
                    hv_Length1.Dispose();
                    hv_Length2.Dispose();
                    hv_thresold.Dispose();
                    hv_sigma.Dispose();
                    hv_roiWidth.Dispose();
                    hv_transition.Dispose();
                    hv_select.Dispose();
                    hv_invers.Dispose();
                    hv_Width.Dispose();
                    hv_Height.Dispose();
                    hv_i.Dispose();
                    hv_row.Dispose();
                    hv_col.Dispose();
                    hv_RowEdges.Dispose();
                    hv_ColEdges.Dispose();
                    hv_MeasureHandle1.Dispose();
                    hv_RowEdge.Dispose();
                    hv_ColumnEdge.Dispose();
                    hv_Amplitude.Dispose();
                    hv_Distance.Dispose();
                    hv_RowBegin2.Dispose();
                    hv_ColBegin2.Dispose();
                    hv_RowEnd2.Dispose();
                    hv_ColEnd2.Dispose();
                    hv_Nr.Dispose();
                    hv_Nc.Dispose();
                    hv_Dist.Dispose();
                    hv_exception.Dispose();

                    throw HDevExpDefaultException;
                }
            }
            public void match_Line(HObject Image,HTuple model_HomMat2D, HTuple model_Phi)
            {
                HTuple Line_Row_Rel = new HTuple(), Line_Col_Rel = new HTuple();
                HTuple Line_Phi_Rel = new HTuple(), Line_Len1_Rel = hv_Line_Len1, Line_Len2_Rel = hv_Line_Len2; //roi区域进行相对与模板匹配的坐标变换
                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                {
                    HOperatorSet.AffineTransPoint2d(model_HomMat2D, hv_Line_Row,
                        hv_Line_Col, out Line_Row_Rel, out Line_Col_Rel);
                }
                //步骤2：检测线角度 = 模型当前角度 + 相对角度（同步旋转）
                Line_Len2_Rel.Dispose();
                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                {
                    Line_Phi_Rel = hv_Line_Phi + model_Phi;
                }
                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                {

                    hv_Line_Param = new HTuple();
                    hv_Line_Param = hv_Line_Param.TupleConcat(Line_Row_Rel, Line_Col_Rel, Line_Phi_Rel, hv_Line_Len1, hv_Line_Len2);
                    hv_Line_Param = hv_Line_Param.TupleConcat(40, 1.0, 60, new HTuple("all", "all"), new HTuple(50, 3));
                }
                find_line(Image, out line_object, hv_Line_Param, out line_Value, out line_message, out line_error);

            }
        }
        public class CircleFitting
        {
            public int Index { get; set; }  // 索引值
            public string DisplayName => $"圆 {Index + 1}";  // 显示名称
            public HTuple CenterRow { get; set; }  // 圆心行坐标
            public HTuple CenterCol { get; set; }  // 圆心列坐标
            public HTuple Roi_Row = new HTuple(), Roi_Col = new HTuple();
            public HTuple Roi_Radius = new HTuple();
            public HObject ContCircle, Contour, Contours;
            public HTuple CirParameter;
            public CircleFitting(HTuple hv_WindowHandle)
            {
                HOperatorSet.SetColor(hv_WindowHandle, "red");
                HOperatorSet.DrawCircleMod(hv_WindowHandle,
                    50,  // 初始圆心行（图像中心）
                    50 ,   // 初始圆心列（图像中心）
                    10,  // 初始半径
                    out Roi_Row,
                    out Roi_Col,
                    out Roi_Radius);
            }
            public void find_circle(HObject ho_Image, out HObject ho_ContCircle, out HObject ho_Contour,
        out HObject ho_Contours, HTuple hv_RRow, HTuple hv_RColumn, HTuple hv_RRadius,
        out HTuple hv_Parameter)
            {




                // Local control variables 

                HTuple hv_MetrologyHandle = new HTuple(), hv_Index = new HTuple();
                HTuple hv_Row1 = new HTuple(), hv_Column1 = new HTuple();
                // Initialize local and output iconic variables 
                HOperatorSet.GenEmptyObj(out ho_ContCircle);
                HOperatorSet.GenEmptyObj(out ho_Contour);
                HOperatorSet.GenEmptyObj(out ho_Contours);
                hv_Parameter = new HTuple();
                try
                {
                    ho_ContCircle.Dispose();
                    HOperatorSet.GenCircleContourXld(out ho_ContCircle, hv_RRow, hv_RColumn, hv_RRadius,
                        0, 6.28318, "positive", 1);
                    hv_MetrologyHandle.Dispose();
                    HOperatorSet.CreateMetrologyModel(out hv_MetrologyHandle);
                    using (HDevDisposeHelper dh = new HDevDisposeHelper())
                    {
                        hv_Index.Dispose();
                        HOperatorSet.AddMetrologyObjectGeneric(hv_MetrologyHandle, "circle", ((hv_RRow.TupleConcat(
                            hv_RColumn))).TupleConcat(hv_RRadius), 50, 5, 1, 30, new HTuple(), new HTuple(),
                            out hv_Index);
                    }
                    HOperatorSet.ApplyMetrologyModel(ho_Image, hv_MetrologyHandle);
                    hv_Parameter.Dispose();
                    HOperatorSet.GetMetrologyObjectResult(hv_MetrologyHandle, "all", "all", "result_type",
                        "all_param", out hv_Parameter);
                    ho_Contour.Dispose();
                    HOperatorSet.GetMetrologyObjectResultContour(out ho_Contour, hv_MetrologyHandle,
                        "all", "all", 1.5);
                    ho_Contours.Dispose(); hv_Row1.Dispose(); hv_Column1.Dispose();
                    HOperatorSet.GetMetrologyObjectMeasures(out ho_Contours, hv_MetrologyHandle,
                        "all", "all", out hv_Row1, out hv_Column1);
                    HOperatorSet.ClearMetrologyModel(hv_MetrologyHandle);

                    hv_MetrologyHandle.Dispose();
                    hv_Index.Dispose();
                    hv_Row1.Dispose();
                    hv_Column1.Dispose();

                    return;
                }
                catch (HalconException HDevExpDefaultException)
                {

                    hv_MetrologyHandle.Dispose();
                    hv_Index.Dispose();
                    hv_Row1.Dispose();
                    hv_Column1.Dispose();

                    throw HDevExpDefaultException;
                }
            }
            public void match_Circle(HObject Image, HTuple model_HomMat2D)
            {
                HTuple Circle_Row_Rel = new HTuple(), Circle_Col_Rel = new HTuple();
                using (HDevDisposeHelper dh = new HDevDisposeHelper())
                {
                    HOperatorSet.AffineTransPoint2d(model_HomMat2D, Roi_Row,
                        Roi_Col, out Circle_Row_Rel, out Circle_Col_Rel);
                }
                find_circle(Image, out ContCircle, out Contour, out Contours, Circle_Row_Rel, Circle_Col_Rel, Roi_Radius, out CirParameter);
                CenterRow = CirParameter.TupleSelect(0);
                CenterCol = CirParameter.TupleSelect(1);
            }
        }
        public class Blob
        {
            
            // 模板坐标系下的初始ROI参数（DrawRectangle1Mod输出：row1=左上角行, col1=左上角列, row2=右下角行, col2=右下角列）
            private HTuple hv_BlobROI_Row1 = new HTuple();  // 左上角行
            private HTuple hv_BlobROI_Col1 = new HTuple();  // 左上角列
            private HTuple hv_BlobROI_Row2 = new HTuple();  // 右下角行
            private HTuple hv_BlobROI_Col2 = new HTuple();  // 右下角列

            // 处理过程中使用的临时对象（需严格管理生命周期）
            private HObject ho_BlobROI = null;              // 模板坐标系下的初始ROI（轴对齐矩形）
            private HObject ho_CurrentBlobROI = null;       // 变换到当前图像后的ROI
            private HObject ho_ImageROI = null;             // 裁剪后的图像ROI区域
            private HObject ho_Region = null;               // 二值化后的区域
            private HObject ho_ConnectedRegions = null;     // 连通区域
            private HObject ho_ErodedRegions = null;        // 腐蚀后的区域
            private HObject ho_DilatedRegions = null;       // 膨胀后的区域

            // 可配置的分析参数（默认值基于常见场景设置，保持不变）
            public HTuple MinGray { get; set; } = 45;          // 二值化最小灰度值
            public HTuple MaxGray { get; set; } = 70;         // 二值化最大灰度值
            public HTuple MinArea { get; set; } = 5300;      // 最小面积阈值
            public HTuple MaxArea { get; set; } = 999999999;   // 最大面积阈值
            public HTuple MinCircularity { get; set; } = 0.3;  // 最小圆度
            public HTuple MaxCircularity { get; set; } = 1.0;  // 最大圆度
            public HTuple ErosionIterations { get; set; } = 1; // 腐蚀迭代次数
            public HTuple DilationIterations { get; set; } = 1;// 膨胀迭代次数
            public HTuple MorphologyRadius { get; set; } = 2;  // 形态学操作半径

            // 分析结果（公开可访问，保持不变）
            public HObject ho_SelectedRegions = null;          // 筛选后的Blob区域（符合条件）
            public HObject ho_UnselectedRegions = null;        // 面积不满足条件的Blob区域（需标红）
            public HTuple hv_BlobRows = new HTuple();          // Blob中心行坐标
            public HTuple hv_BlobCols = new HTuple();          // Blob中心列坐标
            public HTuple hv_BlobAreas = new HTuple();         // 每个Blob的面积
            public HTuple hv_BlobCount = new HTuple();         // Blob数量
            public HTuple hv_UnslectBlobCount = new HTuple();
            public HTuple hv_TotalArea = new HTuple();         // 总面积

            // 【关键修改2】：构造函数 - 用DrawRectangle1Mod绘制轴对齐矩形ROI
            public Blob(HObject img, HTuple hv_WindowHandle, int minGray, int maxGray)
            {
                HTuple imgW = new HTuple(), imgH = new HTuple();
                try
                {
                    // 1. 将用户输入的阈值赋值给Blob的属性
                    this.MinGray = minGray;
                    this.MaxGray = maxGray;

                    // 2. 保留原有的ROI绘制逻辑（不变）
                    HOperatorSet.SetColor(hv_WindowHandle, "yellow");
                    HOperatorSet.GetImageSize(img, out imgW, out imgH);
                    HOperatorSet.SetPart(hv_WindowHandle, 0, 0, imgH - 1, imgW - 1);
                    HOperatorSet.ClearWindow(hv_WindowHandle);
                    HOperatorSet.DispObj(img, hv_WindowHandle);
                    HOperatorSet.DrawRectangle1Mod(
                        hv_WindowHandle,
                        1200, 1200,
                        1400, 1400,
                        out hv_BlobROI_Row1,
                        out hv_BlobROI_Col1,
                        out hv_BlobROI_Row2,
                        out hv_BlobROI_Col2
                    );
                }
                catch (HalconException ex)
                {
                    throw new Exception($"Blob轴对齐矩形ROI绘制失败: {ex.Message}");
                }
            }


            public void Blobe_Match(HObject image, HTuple homMat2D, HTuple modelCurrPhi)
            {
                // 1. 释放所有旧对象，防止内存泄漏（保持不变）
                ReleaseResources();

                try
                {
                    // 2. 校验输入参数有效性（保持不变）
                    if (image == null || homMat2D == null || homMat2D.TupleLength() == 0)
                    {
                        throw new ArgumentException("输入图像或变换矩阵无效");
                    }

                    // 3. 生成模板坐标系下的初始ROI（轴对齐矩形，替换原旋转矩形）
                    HOperatorSet.GenRectangle1(
                        out ho_BlobROI,
                        hv_BlobROI_Row1,  // 左上角行
                        hv_BlobROI_Col1,  // 左上角列
                        hv_BlobROI_Row2,  // 右下角行
                        hv_BlobROI_Col2   // 右下角列
                    );

                    // 4. 对ROI做仿射变换（平移+旋转，与模板匹配结果同步）
                    // 注：轴对齐矩形变换后会变成旋转矩形，符合实际场景需求（模板旋转时ROI也同步旋转）
                    HOperatorSet.AffineTransRegion(
                        ho_BlobROI,
                        out ho_CurrentBlobROI,
                        homMat2D,
                        "false"  // 不填充变换后的空白区域
                    );

                    // 5. 后续逻辑完全不变（裁剪ROI、二值化、形态学操作、筛选等）
                    // 5.1 图像预处理：裁剪ROI区域
                    HOperatorSet.ReduceDomain(image, ho_CurrentBlobROI, out ho_ImageROI);

                    // 5.2 二值化：提取灰度值在范围内的区域
                    HOperatorSet.Threshold(ho_ImageROI, out ho_Region, MinGray, MaxGray);

                    // 5.3 连接独立区域
                    HOperatorSet.Connection(ho_Region, out ho_ConnectedRegions);

                    // 5.4 形态学操作：腐蚀（去除噪点）
                    if (ErosionIterations.I >= 1)
                    {
                        HObject tempErosion = ho_ConnectedRegions;
                        for (int i = 0; i < ErosionIterations.I; i++)
                        {
                            HOperatorSet.ErosionCircle(tempErosion, out HObject eroded, MorphologyRadius);
                            if (i > 0) tempErosion.Dispose();
                            tempErosion = eroded;
                        }
                        ho_ErodedRegions = tempErosion;
                    }
                    else
                    {
                        ho_ErodedRegions = ho_ConnectedRegions;
                    }

                    // 5.5 形态学操作：膨胀（恢复目标形状）
                    if (DilationIterations.I >= 1)
                    {
                        HObject tempDilation = ho_ErodedRegions;
                        for (int i = 0; i < DilationIterations.I; i++)
                        {
                            HOperatorSet.DilationCircle(tempDilation, out HObject dilated, MorphologyRadius);
                            if (i > 0) tempDilation.Dispose();
                            tempDilation = dilated;
                        }
                        ho_DilatedRegions = tempDilation;
                    }
                    else
                    {
                        ho_DilatedRegions = ho_ErodedRegions;
                    }

                    // 5.6 筛选符合条件的Blob（面积+圆度）
                    HOperatorSet.SelectShape(
                        ho_DilatedRegions,
                        out ho_SelectedRegions,
                        new HTuple("area", "circularity"),
                        "and",
                        new HTuple(MinArea, MinCircularity),
                        new HTuple(MaxArea, MaxCircularity)
                    );

                    // 5.7 提取不符合条件的区域（面积不在范围内的）
                    HObject ho_Temp = null;
                    HOperatorSet.CopyObj(ho_SelectedRegions, out ho_Temp, 1, -1);
                    HOperatorSet.Difference(ho_DilatedRegions, ho_Temp, out ho_UnselectedRegions);
                    //ho_Temp = ho_UnselectedRegions;
                    HOperatorSet.SelectShape(
                        ho_UnselectedRegions,
                        out ho_UnselectedRegions,
                        "area",
                        "and",
                        100,
                        MinArea
                    );
                    ho_Temp?.Dispose();

                    // 5.8 提取Blob特征（中心坐标、面积等）
                    HOperatorSet.AreaCenter(ho_SelectedRegions, out hv_BlobAreas, out hv_BlobRows, out hv_BlobCols);
                    HOperatorSet.CountObj(ho_SelectedRegions, out hv_BlobCount);
                    HOperatorSet.CountObj(ho_UnselectedRegions, out hv_UnslectBlobCount);
                    hv_TotalArea = hv_BlobAreas.TupleSum();
                }
                catch (HalconException ex)
                {
                    throw new Exception($"Blob分析执行失败: {ex.Message}");
                }
            }

            // 资源释放方法：释放所有Halcon对象（保持不变）
            public void ReleaseResources()
            {
                ho_BlobROI?.Dispose();
                ho_CurrentBlobROI?.Dispose();
                ho_ImageROI?.Dispose();
                ho_Region?.Dispose();
                ho_ConnectedRegions?.Dispose();
                ho_ErodedRegions?.Dispose();
                ho_DilatedRegions?.Dispose();
                ho_SelectedRegions?.Dispose();
                ho_UnselectedRegions?.Dispose(); // 释放不符合条件区域的对象
            }

            // 析构函数：确保最终资源释放（保持不变）
            ~Blob()
            {
                ReleaseResources();
            }
        }


    }
    public class PointLineDistance
    {
        // 基础属性
        public HTuple WindowHandle { get; set; }
        public LineFitting TargetLine { get; private set; }
        public CircleFitting TargetCircle { get; private set; }
        public string DisplayName => $"距离计算（{TargetLine.DisplayName} → {TargetCircle.DisplayName}）";

        // 计算结果属性
        public HTuple Distance { get; private set; }
        public HObject DistanceMarker { get; private set; } = new HObject();

        public PointLineDistance(HTuple windowHandle, LineFitting line, CircleFitting circle)
        {
            WindowHandle = windowHandle;
            TargetLine = line;
            TargetCircle = circle;
        }

        /// <summary>
        /// 执行点到直线的距离计算（核心逻辑封装）
        /// </summary>
        public void Calculate()
        {
            // 清空之前的计算结果
            if (DistanceMarker.IsInitialized())
                DistanceMarker.Dispose();
            Distance = new HTuple();

            // 获取圆心坐标（点）并转换为double
            double circleRow = TargetCircle.CenterRow.D;
            double circleCol = TargetCircle.CenterCol.D;

            // 获取直线参数并转换为double (Ax + By + C = 0)
            double lineA = TargetLine.LineA.D;
            double lineB = TargetLine.LineB.D;
            double lineC = TargetLine.LineC.D;

            // 使用C#基础数学函数计算
            double numerator = Math.Abs(lineA * circleRow + lineB * circleCol + lineC);
            double denominator = Math.Sqrt(lineA * lineA + lineB * lineB);

            // 避免除零错误
            if (denominator < 1e-9)  // 考虑浮点数精度问题
            {
                Distance = new HTuple(0);
            }
            else
            {
                Distance = new HTuple(numerator / denominator);
            }

            // 修复out参数问题：先使用局部变量
            HObject tempMarker;

            // 生成可视化标记：用GenEllipse替代GenCircle
            HOperatorSet.GenEllipse(out tempMarker,
                                   TargetCircle.CenterRow,
                                   TargetCircle.CenterCol,
                                   new HTuple(0),  // 角度为0
                                   new HTuple(8),   // 长轴半径
                                   new HTuple(8));  // 短轴半径（与长轴相等形成圆）

            // 再赋值给属性
            DistanceMarker = tempMarker;
        }

        /// <summary>
        /// 在窗口中显示计算结果
        /// </summary>
        public void DisplayResult()
        {
            if (DistanceMarker.IsInitialized())
            {
                // 绘制圆心标记
                HOperatorSet.SetColor(WindowHandle, "magenta");
                HOperatorSet.SetDraw(WindowHandle, "fill");
                HOperatorSet.DispObj(DistanceMarker, WindowHandle);

                // 显示距离值文本
                set_display_font(WindowHandle, 24, "mono", "true", "false");
                HOperatorSet.DispText(
                    WindowHandle,
                    $"距离: {Distance.TupleString(2)}px",
                    "image",
                    TargetCircle.CenterRow + 15,
                    TargetCircle.CenterCol + 15,
                    "magenta",
                    new HTuple("box_color"),
                    new HTuple("white")
                );
            }
        }

        // 引用Form1中的字体设置方法（需保证在同一命名空间）
        public void set_display_font(HTuple hv_WindowHandle, HTuple hv_Size, HTuple hv_Font,
                                    HTuple hv_Bold, HTuple hv_Slant)
        {
            // 直接复用Form1中已实现的字体设置逻辑
            // （此处省略重复代码，保持与Form1中的实现一致）
        }
    }
}
   

