using FFmpeg.AutoGen;
using System.Runtime.InteropServices;

namespace FFmpegSharp
{
    public static class Helper
    {
        /// <summary>
        /// 将FFmpeg错误码转换为可读的错误消息
        /// </summary>
        /// <param name="error">FFmpeg错误码</param>
        /// <returns>错误消息字符串</returns>
        public static unsafe string? av_strerror(int error)
        {
            var bufferSize = 1024;
            var buffer = stackalloc byte[bufferSize];
            ffmpeg.av_strerror(error, buffer, (ulong)bufferSize);
            var message = Marshal.PtrToStringAnsi((IntPtr)buffer);
            return message;
        }

        /// <summary>
        /// 如果错误码表示错误，则抛出异常
        /// </summary>
        /// <param name="error">FFmpeg返回码</param>
        /// <returns>原始返回码</returns>
        /// <exception cref="ApplicationException">当返回码小于0时抛出</exception>
        public static int ThrowExceptionIfError(this int error)
        {
            if (error < 0) throw new ApplicationException(av_strerror(error));
            return error;
        }

        /// <summary>
        /// 检测视频数据的编解码器类型
        /// </summary>
        /// <param name="buffer">视频数据缓冲区</param>
        /// <returns>检测到的编解码器ID，无法识别时返回AV_CODEC_ID_NONE</returns>
        public static AVCodecID DetectCodec(byte[] buffer)
        {
            if (buffer == null || buffer.Length < 10) return AVCodecID.AV_CODEC_ID_NONE;

            if (IsH264(buffer)) return AVCodecID.AV_CODEC_ID_H264;

            if (IsH265(buffer)) return AVCodecID.AV_CODEC_ID_HEVC;

            return AVCodecID.AV_CODEC_ID_NONE;
        }

        /// <summary>
        /// 检测是否为H.264编码数据
        /// </summary>
        /// <param name="buffer">视频数据缓冲区</param>
        /// <returns>是否为H.264编码</returns>
        private static bool IsH264(byte[] buffer)
        {
            for (int i = 0; i < buffer.Length - 5; i++)
            {
                if (buffer[i] == 0 && buffer[i + 1] == 0 && buffer[i + 2] == 0 && buffer[i + 3] == 1)
                {
                    byte nalType = (byte)(buffer[i + 4] & 0x1F);
                    return nalType == 7 || nalType == 8;
                }
            }
            return false;
        }

        /// <summary>
        /// 检测是否为H.265/HEVC编码数据
        /// </summary>
        /// <param name="buffer">视频数据缓冲区</param>
        /// <returns>是否为H.265编码</returns>
        private static bool IsH265(byte[] buffer)
        {
            for (int i = 0; i < buffer.Length - 5; i++)
            {
                if (buffer[i] == 0 && buffer[i + 1] == 0 && buffer[i + 2] == 0 && buffer[i + 3] == 1)
                {
                    byte nalUnitType = (byte)(((buffer[i + 4] & 0x7E) >> 1));
                    return nalUnitType == 32 || nalUnitType == 33;
                }
            }
            return false;
        }

        #region 硬件加速检测

        private static AVHWDeviceType? _cachedBestHWDeviceType;

        /// <summary>
        /// 检测指定的硬件加速类型是否可用
        /// </summary>
        /// <param name="hwDeviceType">硬件设备类型</param>
        /// <returns>是否支持该硬件加速</returns>
        public static unsafe bool IsHardwareAccelSupported(AVHWDeviceType hwDeviceType)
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
        /// 获取当前系统最佳可用的硬件加速类型
        /// </summary>
        /// <returns>最佳硬件加速类型，无可用硬件加速时返回AV_HWDEVICE_TYPE_NONE</returns>
        /// <remarks>
        /// 检测优先级：D3D11VA > DXVA2 > CUDA > QSV > Vulkan > OpenCL
        /// 结果会被缓存以提高后续调用性能
        /// </remarks>
        public static AVHWDeviceType GetBestAvailableHardwareDeviceType()
        {
            if (_cachedBestHWDeviceType.HasValue) return _cachedBestHWDeviceType.Value;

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
                if (IsHardwareAccelSupported(type))
                {
                    _cachedBestHWDeviceType = type;
                    return type;
                }
            }

            _cachedBestHWDeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;
            return AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;
        }

        /// <summary>
        /// 获取所有可用的硬件加速类型列表
        /// </summary>
        /// <returns>可用硬件加速类型列表</returns>
        public static List<AVHWDeviceType> GetAllAvailableHardwareDeviceTypes()
        {
            var availableTypes = new List<AVHWDeviceType>();

            AVHWDeviceType type = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;
            while (true)
            {
                type = ffmpeg.av_hwdevice_iterate_types(type);
                if (type == AVHWDeviceType.AV_HWDEVICE_TYPE_NONE) break;
                if (IsHardwareAccelSupported(type)) availableTypes.Add(type);
            }

            return availableTypes;
        }

        /// <summary>
        /// 获取硬件加速类型的友好名称
        /// </summary>
        /// <param name="hwDeviceType">硬件设备类型</param>
        /// <returns>友好名称字符串</returns>
        public static string GetHardwareDeviceTypeName(AVHWDeviceType hwDeviceType)
        {
            return hwDeviceType switch
            {
                AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA => "D3D11VA (Direct3D 11)",
                AVHWDeviceType.AV_HWDEVICE_TYPE_DXVA2 => "DXVA2 (DirectX Video Acceleration)",
                AVHWDeviceType.AV_HWDEVICE_TYPE_CUDA => "CUDA (NVIDIA)",
                AVHWDeviceType.AV_HWDEVICE_TYPE_QSV => "QSV (Intel Quick Sync Video)",
                AVHWDeviceType.AV_HWDEVICE_TYPE_VULKAN => "Vulkan",
                AVHWDeviceType.AV_HWDEVICE_TYPE_OPENCL => "OpenCL",
                AVHWDeviceType.AV_HWDEVICE_TYPE_VDPAU => "VDPAU (NVIDIA Unix)",
                AVHWDeviceType.AV_HWDEVICE_TYPE_VIDEOTOOLBOX => "VideoToolbox (macOS)",
                AVHWDeviceType.AV_HWDEVICE_TYPE_VAAPI => "VAAPI (Linux)",
                _ => hwDeviceType.ToString()
            };
        }

        /// <summary>
        /// 检测网络流解码器是否支持指定的硬件加速
        /// </summary>
        /// <param name="url">网络流地址</param>
        /// <param name="hwDeviceType">硬件设备类型</param>
        /// <returns>是否支持硬件加速</returns>
        public static bool IsHardwareAccelSupported(string url, AVHWDeviceType hwDeviceType)
        {
            if (IsHardwareAccelSupported(hwDeviceType))
            {
                try
                {
                    using var decoder = new UrlDecoder(url, hwDeviceType);
                    return true;
                }
                catch
                {
                    return false;
                }
            }
            else return false;
        }

        /// <summary>
        /// 获取推荐的硬件加速类型列表（按优先级排序）
        /// </summary>
        /// <returns>硬件加速类型数组</returns>
        public static AVHWDeviceType[] GetPreferredHardwareDeviceTypes()
        {
            return new[]
            {
                AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA,
                AVHWDeviceType.AV_HWDEVICE_TYPE_DXVA2,
                AVHWDeviceType.AV_HWDEVICE_TYPE_CUDA,
                AVHWDeviceType.AV_HWDEVICE_TYPE_QSV,
                AVHWDeviceType.AV_HWDEVICE_TYPE_VULKAN,
                AVHWDeviceType.AV_HWDEVICE_TYPE_OPENCL
            };
        }

        /// <summary>
        /// 清除硬件加速缓存，强制重新检测
        /// </summary>
        public static void ClearHardwareAccelCache() => _cachedBestHWDeviceType = null;

        #endregion
    }
}