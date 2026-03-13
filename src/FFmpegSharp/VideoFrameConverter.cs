using FFmpeg.AutoGen;
using System.Runtime.InteropServices;

namespace FFmpegSharp
{
    /// <summary>
    /// 视频帧转换器，用于在不同像素格式之间转换视频帧
    /// </summary>
    /// <remarks>
    /// 该类封装了FFmpeg的sws_scale功能，支持：
    /// - 任意像素格式之间的转换
    /// - 图像缩放
    /// - 硬件加速（可选）
    /// 
    /// 常用转换：
    /// - YUV420P -> BGR24（用于GDI渲染）
    /// - YUV420P -> BGRA（用于GDI+渲染）
    /// - NV12 -> YUV420P（格式统一）
    /// </remarks>
    public unsafe class VideoFrameConverter : IDisposable
    {
        private readonly IntPtr _convertedFrameBufferPtr;
        private readonly int _srcWidth;
        private readonly int _srcHeight;
        private readonly int _dstWidth;
        private readonly int _dstHeight;
        private readonly byte_ptrArray4 _dstData;
        private readonly int_array4 _dstLinesize;
        private SwsContext* _pConvertContext;
        private readonly AVPixelFormat _srcPixelFormat;
        private readonly AVPixelFormat _dstPixelFormat;
        private readonly AVFrame* _dstFrame;
        private AVBufferRef* _hwDeviceContext;
        private readonly bool _useHardwareAccel;

        private bool _isDisposed;

        /// <summary>
        /// 源图像宽度
        /// </summary>
        public int SourceWidth => _srcWidth;

        /// <summary>
        /// 源图像高度
        /// </summary>
        public int SourceHeight => _srcHeight;

        /// <summary>
        /// 目标图像宽度
        /// </summary>
        public int DestinationWidth => _dstWidth;

        /// <summary>
        /// 目标图像高度
        /// </summary>
        public int DestinationHeight => _dstHeight;

        /// <summary>
        /// 是否启用硬件加速
        /// </summary>
        public bool IsHardwareAccelerated => _useHardwareAccel;

        /// <summary>
        /// 初始化视频帧转换器
        /// </summary>
        /// <param name="srcWidth">源图像宽度</param>
        /// <param name="srcHeight">源图像高度</param>
        /// <param name="sourcePixelFormat">源像素格式</param>
        /// <param name="dstWidth">目标图像宽度</param>
        /// <param name="dstHeight">目标图像高度</param>
        /// <param name="destinationPixelFormat">目标像素格式</param>
        /// <param name="enableHardwareAccel">是否启用硬件加速</param>
        /// <param name="hwDeviceType">硬件设备类型</param>
        public VideoFrameConverter(int srcWidth, int srcHeight, AVPixelFormat sourcePixelFormat, int dstWidth, int dstHeight, AVPixelFormat destinationPixelFormat, bool enableHardwareAccel = true, AVHWDeviceType hwDeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
        {
            _srcWidth = srcWidth;
            _srcHeight = srcHeight;
            _dstWidth = dstWidth;
            _dstHeight = dstHeight;
            _srcPixelFormat = sourcePixelFormat;
            _dstPixelFormat = destinationPixelFormat;
            _hwDeviceContext = null;
            _useHardwareAccel = false;

            int swsFlags = ffmpeg.SWS_BILINEAR;

            if (enableHardwareAccel)
            {
                swsFlags |= ffmpeg.SWS_ACCURATE_RND | ffmpeg.SWS_BITEXACT;

                if (TryInitHardwareContext(hwDeviceType, srcWidth, srcHeight, dstWidth, dstHeight, sourcePixelFormat, destinationPixelFormat)) _useHardwareAccel = true;
            }

            _pConvertContext = ffmpeg.sws_getContext(srcWidth, srcHeight, sourcePixelFormat, dstWidth, dstHeight, destinationPixelFormat, swsFlags, null, null, null);

            if (_pConvertContext == null) throw new ApplicationException("Could not initialize the conversion context.");

            var convertedFrameBufferSize = ffmpeg.av_image_get_buffer_size(destinationPixelFormat, dstWidth, dstHeight, 1).ThrowExceptionIfError();

            _convertedFrameBufferPtr = Marshal.AllocHGlobal(convertedFrameBufferSize);
            _dstData = new byte_ptrArray4();
            _dstLinesize = new int_array4();

            ffmpeg.av_image_fill_arrays(ref _dstData, ref _dstLinesize, (byte*)_convertedFrameBufferPtr, destinationPixelFormat, dstWidth, dstHeight, 1).ThrowExceptionIfError();

            _dstFrame = ffmpeg.av_frame_alloc();
            _dstFrame->width = _dstWidth;
            _dstFrame->height = _dstHeight;
            _dstFrame->data.UpdateFrom(_dstData);
            _dstFrame->linesize.UpdateFrom(_dstLinesize);
            _dstFrame->format = (int)_dstPixelFormat;
        }

        /// <summary>
        /// 尝试初始化硬件加速上下文
        /// </summary>
        private bool TryInitHardwareContext(AVHWDeviceType hwDeviceType, int srcWidth, int srcHeight, int dstWidth, int dstHeight, AVPixelFormat srcFormat, AVPixelFormat dstFormat)
        {
            if (hwDeviceType == AVHWDeviceType.AV_HWDEVICE_TYPE_NONE) hwDeviceType = GetBestHardwareDeviceType();

            if (hwDeviceType == AVHWDeviceType.AV_HWDEVICE_TYPE_NONE) return false;

            AVBufferRef* hwDeviceCtx = null;
            int ret = ffmpeg.av_hwdevice_ctx_create(&hwDeviceCtx, hwDeviceType, null, null, 0);

            if (ret < 0 || hwDeviceCtx == null) return false;

            _hwDeviceContext = hwDeviceCtx;
            return true;
        }

        /// <summary>
        /// 获取当前系统最佳可用的硬件设备类型
        /// </summary>
        /// <returns>最佳硬件设备类型</returns>
        public static AVHWDeviceType GetBestHardwareDeviceType()
        {
            AVHWDeviceType[] preferredTypes = new[]
            {
                AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA,
                AVHWDeviceType.AV_HWDEVICE_TYPE_DXVA2,
                AVHWDeviceType.AV_HWDEVICE_TYPE_CUDA,
                AVHWDeviceType.AV_HWDEVICE_TYPE_QSV,
                AVHWDeviceType.AV_HWDEVICE_TYPE_VULKAN,
                AVHWDeviceType.AV_HWDEVICE_TYPE_OPENCL
            };

            foreach (var type in preferredTypes)
            {
                AVBufferRef* deviceCtx = null;
                int ret = ffmpeg.av_hwdevice_ctx_create(&deviceCtx, type, null, null, 0);
                if (ret >= 0 && deviceCtx != null)
                {
                    ffmpeg.av_buffer_unref(&deviceCtx);
                    return type;
                }
            }

            return AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;
        }

        /// <summary>
        /// 检测指定硬件加速类型是否可用
        /// </summary>
        /// <param name="hwDeviceType">硬件设备类型</param>
        /// <returns>是否可用</returns>
        public static bool IsHardwareAccelAvailable(AVHWDeviceType hwDeviceType)
        {
            AVBufferRef* deviceCtx = null;
            int ret = ffmpeg.av_hwdevice_ctx_create(&deviceCtx, hwDeviceType, null, null, 0);
            if (ret >= 0 && deviceCtx != null)
            {
                ffmpeg.av_buffer_unref(&deviceCtx);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 释放资源
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            Marshal.FreeHGlobal(_convertedFrameBufferPtr);

            if (_pConvertContext != null)
            {
                ffmpeg.sws_freeContext(_pConvertContext);
                _pConvertContext = null;
            }

            if (_hwDeviceContext != null)
            {
                var ctx = _hwDeviceContext;
                ffmpeg.av_buffer_unref(&ctx);
            }

            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// 转换原始数据指针
        /// </summary>
        /// <param name="srcData">源数据指针</param>
        /// <returns>转换后的AVFrame</returns>
        public AVFrame Convert(IntPtr srcData) => Convert((byte*)srcData);

        /// <summary>
        /// 转换字节数组数据
        /// </summary>
        /// <param name="srcData">源数据数组</param>
        /// <returns>转换后的AVFrame</returns>
        public AVFrame Convert(byte[] srcData)
        {
            AVFrame result;
            fixed (byte* pSrcData = srcData)
            {
                result = Convert(pSrcData);
            }
            return result;
        }

        /// <summary>
        /// 转换原始数据指针
        /// </summary>
        /// <param name="pSrcData">源数据指针</param>
        /// <returns>转换后的AVFrame</returns>
        public AVFrame Convert(byte* pSrcData)
        {
            byte_ptrArray4 src = new byte_ptrArray4();
            int_array4 srcStride = new int_array4();

            ffmpeg.av_image_fill_arrays(ref src, ref srcStride, pSrcData, _srcPixelFormat, _srcWidth, _srcHeight, 1).ThrowExceptionIfError();

            ffmpeg.sws_scale(_pConvertContext, src, srcStride, 0, _srcHeight, _dstData, _dstLinesize).ThrowExceptionIfError();

            var data = new byte_ptrArray8();
            data.UpdateFrom(_dstData);
            var linesize = new int_array8();
            linesize.UpdateFrom(_dstLinesize);

            return new AVFrame
            {
                data = data,
                linesize = linesize,
                width = _dstWidth,
                height = _dstHeight,
                format = (int)_dstPixelFormat
            };
        }

        /// <summary>
        /// 转换并输出到缓冲区
        /// </summary>
        /// <param name="srcData">源数据数组</param>
        /// <returns>转换后的数据缓冲区</returns>
        public byte[] ConvertToBuffer(byte[] srcData)
        {
            byte_ptrArray4 src = new byte_ptrArray4();
            int_array4 srcStride = new int_array4();

            fixed (byte* pSrcData = srcData)
            {
                ffmpeg.av_image_fill_arrays(ref src, ref srcStride, pSrcData, _srcPixelFormat, _srcWidth, _srcHeight, 1).ThrowExceptionIfError();
            }

            ffmpeg.sws_scale(_pConvertContext, src, srcStride, 0, _srcHeight, _dstData, _dstLinesize).ThrowExceptionIfError();

            int outputBufferSize = ffmpeg.av_image_get_buffer_size(_dstPixelFormat, _dstWidth, _dstHeight, 1);
            byte[] outputBuffer = new byte[outputBufferSize];

            fixed (byte* pOutData = outputBuffer)
            {
                ffmpeg.av_image_copy_to_buffer(pOutData, outputBufferSize, _dstData, _dstLinesize, _dstPixelFormat, _dstWidth, _dstHeight, 1).ThrowExceptionIfError();
            }
            return outputBuffer;
        }

        /// <summary>
        /// 转换AVFrame
        /// </summary>
        /// <param name="frame">源视频帧</param>
        /// <returns>转换后的AVFrame</returns>
        public AVFrame Convert(AVFrame frame)
        {
            try
            {
                int result = ffmpeg.av_frame_copy_props(&frame, _dstFrame);

                if (result >= 0)
                    result = ffmpeg.sws_scale(_pConvertContext, frame.data, frame.linesize, 0, frame.height, _dstData, _dstLinesize);

                if (result < 0)
                {
                    return new AVFrame
                    {
                        width = 0,
                        height = 0
                    };
                }
                var data = new byte_ptrArray8();
                data.UpdateFrom(_dstData);
                var linesize = new int_array8();
                linesize.UpdateFrom(_dstLinesize);
                return new AVFrame
                {
                    data = data,
                    linesize = linesize,
                    width = _dstWidth,
                    height = _dstHeight,
                    format = (int)_dstPixelFormat
                };
            }
            catch
            {
                return new AVFrame
                {
                    width = 0,
                    height = 0
                };
            }
        }

        /// <summary>
        /// 将转换后的帧数据复制到字节数组
        /// </summary>
        /// <param name="frame">转换后的帧</param>
        /// <returns>帧数据字节数组</returns>
        public byte[] ConvertFrame(ref AVFrame frame)
        {
            int outputBufferSize = ffmpeg.av_image_get_buffer_size(_dstPixelFormat, _dstWidth, _dstHeight, 1);
            byte[] outputBuffer = new byte[outputBufferSize];

            fixed (byte* pOutData = outputBuffer)
            {
                ffmpeg.av_image_copy_to_buffer(pOutData, outputBufferSize, _dstData, _dstLinesize, _dstPixelFormat, _dstWidth, _dstHeight, 1).ThrowExceptionIfError();
            }

            return outputBuffer;
        }

        /// <summary>
        /// 静态方法：将帧转换为RGB24格式
        /// </summary>
        /// <param name="frame">源帧指针</param>
        /// <param name="width">图像宽度</param>
        /// <param name="height">图像高度</param>
        /// <param name="srcPixelFormat">源像素格式</param>
        /// <returns>RGB24数据</returns>
        public static byte[] ConvertFrameToRGB24(AVFrame* frame, int width, int height, AVPixelFormat srcPixelFormat)
        {
            using var converter = new VideoFrameConverter(width, height, srcPixelFormat, width, height, AVPixelFormat.AV_PIX_FMT_BGR24);
            var convertedFrame = converter.Convert(*frame);
            return converter.ConvertFrame(ref convertedFrame);
        }

        /// <summary>
        /// 静态方法：将帧转换为YUV420P格式
        /// </summary>
        /// <param name="frame">源帧指针</param>
        /// <param name="width">图像宽度</param>
        /// <param name="height">图像高度</param>
        /// <param name="srcPixelFormat">源像素格式</param>
        /// <returns>YUV420P数据</returns>
        public static byte[] ConvertFrameToYUV420P(AVFrame* frame, int width, int height, AVPixelFormat srcPixelFormat)
        {
            using var converter = new VideoFrameConverter(width, height, srcPixelFormat, width, height, AVPixelFormat.AV_PIX_FMT_YUV420P);
            var convertedFrame = converter.Convert(*frame);
            return converter.ConvertFrame(ref convertedFrame);
        }

        /// <summary>
        /// 静态方法：将帧转换为NV12格式
        /// </summary>
        /// <param name="frame">源帧指针</param>
        /// <param name="width">图像宽度</param>
        /// <param name="height">图像高度</param>
        /// <param name="srcPixelFormat">源像素格式</param>
        /// <returns>NV12数据</returns>
        public static byte[] ConvertFrameToNV12(AVFrame* frame, int width, int height, AVPixelFormat srcPixelFormat)
        {
            using var converter = new VideoFrameConverter(width, height, srcPixelFormat, width, height, AVPixelFormat.AV_PIX_FMT_NV12);
            var convertedFrame = converter.Convert(*frame);
            return converter.ConvertFrame(ref convertedFrame);
        }
    }
}