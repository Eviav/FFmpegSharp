using FFmpeg.AutoGen;

namespace FFmpegSharp
{
    /// <summary>
    /// 网络视频流解码器，用于解码在线视频地址（如RTMP、RTSP、SRT等网络流）
    /// </summary>
    /// <remarks>
    /// 适用场景：
    /// - RTMP直播流
    /// - RTSP监控流
    /// - SRT低延迟传输流
    /// - HTTP流媒体
    /// 
    /// 特点：
    /// - 支持多种网络协议
    /// - 可配置硬件加速
    /// - 自动处理网络延迟和缓冲
    /// </remarks>
    public unsafe class UrlDecoder : StreamDecoder
    {
        /// <summary>
        /// 初始化网络视频流解码器
        /// </summary>
        /// <param name="url">网络流地址（如rtmp://、rtsp://、srt://等）</param>
        /// <param name="hwDeviceType">硬件加速设备类型，默认不使用硬件加速</param>
        public UrlDecoder(string url, AVHWDeviceType hwDeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
        {
            _hwDeviceType = hwDeviceType;
            var pFormatContext = _pFormatContext;

            AVDictionary* options = null;
            if (url.StartsWith("srt://", StringComparison.OrdinalIgnoreCase))
            {
                ffmpeg.av_dict_set(&options, "listen", "0", 0);
                ffmpeg.av_dict_set(&options, "latency", "200", 0);
            }

            ffmpeg.avformat_open_input(&pFormatContext, url, null, &options).ThrowExceptionIfError();

            if (options != null) ffmpeg.av_dict_free(&options);

            AVDictionary* formatOptions = null;
            if (url.StartsWith("srt://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase))
            {
                ffmpeg.av_dict_set(&formatOptions, "probesize", "32", 0);
                ffmpeg.av_dict_set(&formatOptions, "analyzeduration", "0", 0);
            }

            ffmpeg.avformat_find_stream_info(_pFormatContext, &formatOptions).ThrowExceptionIfError();

            if (formatOptions != null) ffmpeg.av_dict_free(&formatOptions);

            Init(hwDeviceType);
        }

        protected override bool OnReadFrameError(int error)
        {
            if (error == ffmpeg.AVERROR(5))// EIO
            {
                Thread.Sleep(100);
                return true;
            }
            if (error == ffmpeg.AVERROR(11))// EAGAIN
            {
                Thread.Sleep(10);
                return true;
            }
            return false;
        }
    }
}