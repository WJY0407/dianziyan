using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HalconDotNet;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
namespace HALCON_app1
{
    internal class HalconImageProcessor
    {
        /// <summary>
        /// 直线拟合
        /// </summary>
        /// <param name="parameters">输入参数（参考原find_line的PARAMS）</param>
        /// <param name="lineParams">输出：直线参数（起点、终点）</param>
        /// <param name="errorMsg">错误信息</param>
        /// <returns>是否成功</returns>
        public bool FindLine(HObject image,HTuple parameters, out HTuple lineParams, out string errorMsg)
        {
            errorMsg = string.Empty;
            lineParams = new HTuple();
            HObject lineContour = null;

            try
            {
                if (image == null)
                {
                    errorMsg = "请先加载图像";
                    return false;
                }

                // 解析输入参数（对应原find_line的PARAMS）
                HTuple row = parameters.TupleSelect(0);
                HTuple col = parameters.TupleSelect(1);
                HTuple phi = parameters.TupleSelect(2);
                HTuple length1 = parameters.TupleSelect(3);
                HTuple length2 = parameters.TupleSelect(4);
                HTuple threshold = parameters.TupleSelect(5);
                HTuple sigma = parameters.TupleSelect(6);

                // 提取边缘点（简化版，保留核心逻辑）
                HOperatorSet.GetImageSize(image, out HTuple width, out HTuple height);
                HOperatorSet.GenMeasureRectangle2(row, col, phi, length1, length2, width, height,
                                               "nearest_neighbor", out HTuple measureHandle);

                HOperatorSet.MeasurePos(image, measureHandle, sigma, threshold,
                                      "all", "all", out HTuple rowEdges, out HTuple colEdges, out _, out _);

                // 拟合直线
                HOperatorSet.GenContourPolygonXld(out HObject contour, rowEdges, colEdges);
                HOperatorSet.SmoothContoursXld(contour, out HObject smoothed, 5);
                HOperatorSet.FitLineContourXld(smoothed, "tukey", -1, 0, 5, 2,
                                             out HTuple rowBegin, out HTuple colBegin,
                                             out HTuple rowEnd, out HTuple colEnd, out _, out _, out _);

                // 输出直线参数
                lineParams = rowBegin.TupleConcat(colBegin).TupleConcat(rowEnd).TupleConcat(colEnd);             
                HOperatorSet.CloseMeasure(measureHandle);
                return true;
            }
            catch (HalconException ex)
            {
                errorMsg = $"直线拟合失败: {ex.Message}";
                return false;
            }
            finally
            {
                lineContour?.Dispose();
            }
        }
    }
}
