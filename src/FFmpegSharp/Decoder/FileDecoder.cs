using FFmpeg.AutoGen;

namespace FFmpegSharp
{
    /// <summary>
    /// 本地视频文件解码器，用于解码本地视频文件
    /// </summary>
    /// <remarks>
    /// 适用场景：
    /// - 本地视频文件播放
    /// - 视频文件信息获取
    /// - 视频帧提取
    /// 
    /// 特点：
    /// - 支持Seek定位
    /// - 支持获取视频元数据
    /// - 支持硬件加速解码
    /// </remarks>
    public unsafe class FileDecoder : StreamDecoder
    {
        private readonly string _filePath;

        private double _timeBase;

        /// <summary>
        /// 初始化本地视频文件解码器
        /// </summary>
        /// <param name="filePath">本地视频文件路径</param>
        /// <param name="hwDeviceType">硬件加速设备类型，默认不使用硬件加速</param>
        /// <exception cref="FileNotFoundException">文件不存在时抛出</exception>
        public FileDecoder(string filePath, AVHWDeviceType hwDeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
        {
            _filePath = filePath;
            _hwDeviceType = hwDeviceType;
            var pFormatContext = _pFormatContext;

            ffmpeg.avformat_open_input(&pFormatContext, filePath, null, null).ThrowExceptionIfError();
            ffmpeg.avformat_find_stream_info(_pFormatContext, null).ThrowExceptionIfError();

            Init(hwDeviceType);

            var stream = _pFormatContext->streams[_streamIndex];
            _timeBase = ffmpeg.av_q2d(stream->time_base);
            Duration = TimeSpan.FromSeconds(_pFormatContext->duration / (double)ffmpeg.AV_TIME_BASE);
            FrameRate = ffmpeg.av_q2d(stream->r_frame_rate);
            TotalFrames = stream->nb_frames;
        }

        /// <summary>
        /// 获取视频总时长
        /// </summary>
        public TimeSpan Duration { get; }

        /// <summary>
        /// 获取视频帧率
        /// </summary>
        public double FrameRate { get; }

        /// <summary>
        /// 获取视频总帧数
        /// </summary>
        public long TotalFrames { get; }

        /// <summary>
        /// 获取视频文件路径
        /// </summary>
        public string FilePath => _filePath;

        /// <summary>
        /// 获取或设置当前播放位置（秒）
        /// </summary>
        public double CurrentPosition { get; private set; }

        protected override void OnEnd()
        {
            Dispose();
            base.OnEnd();
        }

        #region 定位功能

        /// <summary>
        /// 定位到指定时间点
        /// </summary>
        /// <param name="position">目标时间位置</param>
        /// <returns>定位是否成功</returns>
        public bool Seek(TimeSpan position)
        {
            if (_isDisposed) return false;

            long targetPts = (long)(position.TotalSeconds / _timeBase);

            int ret = ffmpeg.av_seek_frame(_pFormatContext, _streamIndex, targetPts, ffmpeg.AVSEEK_FLAG_BACKWARD);
            if (ret < 0)
            {
                ret = ffmpeg.av_seek_frame(_pFormatContext, -1, targetPts, ffmpeg.AVSEEK_FLAG_BACKWARD);
                if (ret < 0) return false;
            }

            ffmpeg.avcodec_flush_buffers(_pCodecContext);
            CurrentPosition = position.TotalSeconds;

            return true;
        }

        /// <summary>
        /// 定位到指定帧号
        /// </summary>
        /// <param name="frameNumber">目标帧号</param>
        /// <returns>定位是否成功</returns>
        public bool SeekToFrame(long frameNumber)
        {
            if (_isDisposed) return false;

            double timeInSeconds = frameNumber / FrameRate;
            return Seek(TimeSpan.FromSeconds(timeInSeconds));
        }

        /// <summary>
        /// 定位到指定百分比位置
        /// </summary>
        /// <param name="percentage">位置百分比（0-1）</param>
        /// <returns>定位是否成功</returns>
        public bool SeekToPercentage(double percentage)
        {
            if (percentage < 0 || percentage > 1) return false;
            return Seek(TimeSpan.FromSeconds(Duration.TotalSeconds * percentage));
        }

        #endregion

        #region 文件信息

        /// <summary>
        /// 获取视频文件的详细信息
        /// </summary>
        /// <returns>视频文件信息对象</returns>
        public VideoFileInfo GetVideoInfo()
        {
            var info = new VideoFileInfo
            {
                FilePath = _filePath,
                CodecName = CodecName,
                Width = FrameSize.Width,
                Height = FrameSize.Height,
                Duration = Duration,
                FrameRate = FrameRate,
                TotalFrames = TotalFrames,
                PixelFormat = PixelFormat.ToString(),
                IsHardwareAccelerated = IsHardwareAccelerated,
                HardwareDeviceType = _hwDeviceType.ToString()
            };

            return info;
        }

        #endregion
    }

    /// <summary>
    /// 视频文件信息类，包含视频文件的所有元数据
    /// </summary>
    public class VideoFileInfo
    {
        /// <summary>
        /// 文件路径
        /// </summary>
        public string FilePath { get; set; } = string.Empty;

        /// <summary>
        /// 编解码器名称
        /// </summary>
        public string CodecName { get; set; } = string.Empty;

        /// <summary>
        /// 视频宽度
        /// </summary>
        public int Width { get; set; }

        /// <summary>
        /// 视频高度
        /// </summary>
        public int Height { get; set; }

        /// <summary>
        /// 视频总时长
        /// </summary>
        public TimeSpan Duration { get; set; }

        /// <summary>
        /// 帧率
        /// </summary>
        public double FrameRate { get; set; }

        /// <summary>
        /// 总帧数
        /// </summary>
        public long TotalFrames { get; set; }

        /// <summary>
        /// 像素格式
        /// </summary>
        public string PixelFormat { get; set; } = string.Empty;

        /// <summary>
        /// 是否启用硬件加速
        /// </summary>
        public bool IsHardwareAccelerated { get; set; }

        /// <summary>
        /// 硬件设备类型
        /// </summary>
        public string HardwareDeviceType { get; set; } = string.Empty;
    }
}