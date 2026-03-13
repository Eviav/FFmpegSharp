using FFmpeg.AutoGen;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace FFmpegSharp
{
    /// <summary>
    /// 裸流解码器，用于解码自定义的原始视频数据流（如H.264/H.265裸流）。
    /// 该解码器不依赖容器格式，直接对编码后的视频数据进行解码。
    /// </summary>
    /// <remarks>
    /// 适用场景：
    /// - 从网络接收的裸流数据
    /// - 自定义封装格式的视频数据
    /// - 需要手动管理解码过程的场景
    /// 
    /// 支持输出格式：
    /// - RGB/BGR24 格式（适用于GDI渲染）
    /// - YUV420P 格式（适用于WPF等渲染）
    /// - 原始AVFrame帧
    /// </remarks>
    public unsafe class RawDecoder : IDisposable
    {
        AVCodecContext* _decoderContext;
        AVCodecID? _codecID;
        AVBufferRef* _hwDeviceContext;
        AVHWDeviceType _hwDeviceType;

        VideoFrameConverter? _converter;

        bool _isDisposed;
        bool _isInitialized;

        int _lastWidth, _lastHeight;
        AVPixelFormat _lastPixelFormat;

        byte[]? _extradata;

        AVBSFContext* _bsfContext;
        bool _useAVCC;

        /// <summary>
        /// 初始化裸流解码器
        /// </summary>
        /// <param name="hwDeviceType">硬件加速设备类型，默认不使用硬件加速</param>
        public RawDecoder(AVHWDeviceType hwDeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
        {
            _hwDeviceType = hwDeviceType;
            _hwDeviceContext = null;
        }

        public RawDecoder SetExtradata(byte[]? extradata)
        {
            _extradata = extradata;
            _useAVCC = extradata != null && extradata.Length > 0 && extradata[0] == 1;
            return this;
        }

        /// <summary>
        /// 初始化解码器上下文
        /// </summary>
        /// <param name="codecID">编解码器ID</param>
        void InitialiseDecoder(AVCodecID codecID)
        {
            if (_codecID == codecID && _isInitialized) return;

            DisposeContext();
            _codecID = codecID;

            var codec = ffmpeg.avcodec_find_decoder(codecID);
            if (codec == null) throw new ApplicationException($"Codec decoder could not be found for {codecID}.");

            _decoderContext = ffmpeg.avcodec_alloc_context3(codec);
            if (_decoderContext == null) throw new ApplicationException("Failed to allocate decoder codec context.");

            if (_hwDeviceType != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
            {
                AVBufferRef* hwDeviceCtx = null;
                int ret = ffmpeg.av_hwdevice_ctx_create(&hwDeviceCtx, _hwDeviceType, null, null, 0);
                if (ret >= 0 && hwDeviceCtx != null)
                {
                    _hwDeviceContext = hwDeviceCtx;
                    _decoderContext->hw_device_ctx = ffmpeg.av_buffer_ref(_hwDeviceContext);
                }
            }

            if (_extradata != null && _extradata.Length > 0)
            {
                _decoderContext->extradata = (byte*)ffmpeg.av_mallocz((ulong)(_extradata.Length + ffmpeg.AV_INPUT_BUFFER_PADDING_SIZE));
                if (_decoderContext->extradata != null)
                {
                    Marshal.Copy(_extradata, 0, (IntPtr)_decoderContext->extradata, _extradata.Length);
                    _decoderContext->extradata_size = _extradata.Length;
                }
            }

            ffmpeg.avcodec_open2(_decoderContext, codec, null).ThrowExceptionIfError();

            if (_useAVCC && _extradata != null && _extradata.Length > 0) InitBitstreamFilter(codecID);

            _isInitialized = true;
        }

        void InitBitstreamFilter(AVCodecID codecID)
        {
            string? filterName = codecID switch
            {
                AVCodecID.AV_CODEC_ID_H264 => "h264_mp4toannexb",
                AVCodecID.AV_CODEC_ID_HEVC => "hevc_mp4toannexb",
                _ => null
            };

            if (filterName == null) return;

            var bsf = ffmpeg.av_bsf_get_by_name(filterName);
            if (bsf == null) return;

            AVBSFContext* bsfCtx = null;
            int ret = ffmpeg.av_bsf_alloc(bsf, &bsfCtx);
            if (ret < 0) return;

            ret = ffmpeg.avcodec_parameters_from_context(bsfCtx->par_in, _decoderContext);
            if (ret < 0)
            {
                var tmp = bsfCtx;
                ffmpeg.av_bsf_free(&tmp);
                return;
            }

            ret = ffmpeg.av_bsf_init(bsfCtx);
            if (ret < 0)
            {
                var tmp = bsfCtx;
                ffmpeg.av_bsf_free(&tmp);
                return;
            }

            _bsfContext = bsfCtx;
        }

        /// <summary>
        /// 获取当前编解码器名称
        /// </summary>
        /// <returns>编解码器名称，未初始化时返回null</returns>
        public string? GetCodecName()
        {
            if (_codecID.HasValue) return ffmpeg.avcodec_get_name(_codecID.Value);
            return null;
        }

        /// <summary>
        /// 是否启用硬件加速
        /// </summary>
        public bool IsHardwareAccelerated => _hwDeviceContext != null;

        #region RGB解码输出

        /// <summary>
        /// 解码裸流数据并输出RGB格式
        /// </summary>
        /// <param name="codecID">编解码器ID（如AV_CODEC_ID_H264）</param>
        /// <param name="buffer">编码后的视频数据</param>
        /// <param name="rgb">输出的RGB数据（BGR24格式）</param>
        /// <param name="width">输出图像宽度</param>
        /// <param name="height">输出图像高度</param>
        /// <returns>解码是否成功</returns>
        public bool TryDecodeRGB24(AVCodecID codecID, byte[] buffer, [NotNullWhen(true)] out byte[]? rgb, out int width, out int height)
        {
            InitialiseDecoder(codecID);
            AVPacket* packet = ffmpeg.av_packet_alloc();
            if (_bsfContext == null)
            {
                try
                {
                    ffmpeg.av_new_packet(packet, buffer.Length).ThrowExceptionIfError();
                    Marshal.Copy(buffer, 0, (IntPtr)packet->data, buffer.Length);
                    return DecodeData(packet, AVPixelFormat.AV_PIX_FMT_BGR24, out rgb, out width, out height);
                }
                catch
                {
                    rgb = null;
                    width = height = 0;
                    return false;
                }
                finally
                {
                    ffmpeg.av_packet_unref(packet);
                    ffmpeg.av_packet_free(&packet);
                }
            }
            else
            {
                AVPacket* filteredPacket = ffmpeg.av_packet_alloc();
                try
                {
                    ffmpeg.av_new_packet(packet, buffer.Length).ThrowExceptionIfError();
                    Marshal.Copy(buffer, 0, (IntPtr)packet->data, buffer.Length);

                    AVPacket* packetToDecode = packet;

                    int sendRet = ffmpeg.av_bsf_send_packet(_bsfContext, packet);
                    if (sendRet < 0)
                    {
                        rgb = null;
                        width = height = 0;
                        return false;
                    }

                    int recvRet = ffmpeg.av_bsf_receive_packet(_bsfContext, filteredPacket);
                    if (recvRet < 0)
                    {
                        rgb = null;
                        width = height = 0;
                        return false;
                    }
                    packetToDecode = filteredPacket;

                    return DecodeData(packetToDecode, AVPixelFormat.AV_PIX_FMT_BGR24, out rgb, out width, out height);
                }
                catch (Exception)
                {
                    rgb = null;
                    width = height = 0;
                    return false;
                }
                finally
                {
                    ffmpeg.av_packet_unref(filteredPacket);
                    ffmpeg.av_packet_free(&filteredPacket);
                    ffmpeg.av_packet_unref(packet);
                    ffmpeg.av_packet_free(&packet);
                }
            }
        }

        #endregion

        #region YUV解码输出

        /// <summary>
        /// 解码裸流数据并输出YUV420P格式
        /// </summary>
        /// <param name="codecID">编解码器ID（如AV_CODEC_ID_H264）</param>
        /// <param name="buffer">编码后的视频数据</param>
        /// <param name="yuv">输出的YUV数据</param>
        /// <param name="width">输出图像宽度</param>
        /// <param name="height">输出图像高度</param>
        /// <returns>解码是否成功</returns>
        public bool TryDecodeoYUV(AVCodecID codecID, byte[] buffer, [NotNullWhen(true)] out byte[]? rgb, out int width, out int height)
        {
            InitialiseDecoder(codecID);
            AVPacket* packet = ffmpeg.av_packet_alloc();
            if (_bsfContext == null)
            {
                try
                {
                    ffmpeg.av_new_packet(packet, buffer.Length).ThrowExceptionIfError();
                    Marshal.Copy(buffer, 0, (IntPtr)packet->data, buffer.Length);
                    return DecodeData(packet, AVPixelFormat.AV_PIX_FMT_YUV420P, out rgb, out width, out height);
                }
                catch
                {
                    rgb = null;
                    width = height = 0;
                    return false;
                }
                finally
                {
                    ffmpeg.av_packet_unref(packet);
                    ffmpeg.av_packet_free(&packet);
                }
            }
            else
            {
                AVPacket* filteredPacket = ffmpeg.av_packet_alloc();
                try
                {
                    ffmpeg.av_new_packet(packet, buffer.Length).ThrowExceptionIfError();
                    Marshal.Copy(buffer, 0, (IntPtr)packet->data, buffer.Length);

                    AVPacket* packetToDecode = packet;

                    int sendRet = ffmpeg.av_bsf_send_packet(_bsfContext, packet);
                    if (sendRet < 0)
                    {
                        rgb = null;
                        width = height = 0;
                        return false;
                    }

                    int recvRet = ffmpeg.av_bsf_receive_packet(_bsfContext, filteredPacket);
                    if (recvRet < 0)
                    {
                        rgb = null;
                        width = height = 0;
                        return false;
                    }
                    packetToDecode = filteredPacket;

                    return DecodeData(packetToDecode, AVPixelFormat.AV_PIX_FMT_YUV420P, out rgb, out width, out height);
                }
                catch (Exception)
                {
                    rgb = null;
                    width = height = 0;
                    return false;
                }
                finally
                {
                    ffmpeg.av_packet_unref(filteredPacket);
                    ffmpeg.av_packet_free(&filteredPacket);
                    ffmpeg.av_packet_unref(packet);
                    ffmpeg.av_packet_free(&packet);
                }
            }
        }

        #endregion

        #region 原始帧解码

        /// <summary>
        /// 解码裸流数据并输出原始AVFrame
        /// </summary>
        /// <param name="codecID">编解码器ID（如AV_CODEC_ID_H264）</param>
        /// <param name="buffer">编码后的视频数据</param>
        /// <param name="frame">输出的AVFrame帧</param>
        /// <returns>解码是否成功</returns>
        public bool TryDecode(AVCodecID codecID, byte[] buffer, out AVFrame frame)
        {
            InitialiseDecoder(codecID);
            AVPacket* packet = ffmpeg.av_packet_alloc();
            if (_bsfContext == null)
            {
                try
                {
                    ffmpeg.av_new_packet(packet, buffer.Length).ThrowExceptionIfError();
                    Marshal.Copy(buffer, 0, (IntPtr)packet->data, buffer.Length);
                    return DecodeFrame(packet, out frame);
                }
                catch
                {
                    frame = new AVFrame();
                    return false;
                }
                finally
                {
                    ffmpeg.av_packet_unref(packet);
                    ffmpeg.av_packet_free(&packet);
                }
            }
            else
            {
                AVPacket* filteredPacket = ffmpeg.av_packet_alloc();
                try
                {
                    ffmpeg.av_new_packet(packet, buffer.Length).ThrowExceptionIfError();
                    Marshal.Copy(buffer, 0, (IntPtr)packet->data, buffer.Length);

                    AVPacket* packetToDecode = packet;

                    int sendRet = ffmpeg.av_bsf_send_packet(_bsfContext, packet);
                    if (sendRet < 0)
                    {
                        frame = new AVFrame();
                        return false;
                    }

                    int recvRet = ffmpeg.av_bsf_receive_packet(_bsfContext, filteredPacket);
                    if (recvRet < 0)
                    {
                        frame = new AVFrame();
                        return false;
                    }
                    packetToDecode = filteredPacket;

                    return DecodeFrame(packetToDecode, out frame);
                }
                catch (Exception)
                {
                    frame = new AVFrame();
                    return false;
                }
                finally
                {
                    ffmpeg.av_packet_unref(filteredPacket);
                    ffmpeg.av_packet_free(&filteredPacket);
                    ffmpeg.av_packet_unref(packet);
                    ffmpeg.av_packet_free(&packet);
                }
            }
        }

        bool DecodeFrame(AVPacket* packet, out AVFrame frame)
        {
            AVFrame* decodedFrame = ffmpeg.av_frame_alloc();
            AVFrame* hwFrame = ffmpeg.av_frame_alloc();

            try
            {
                int sendResult = ffmpeg.avcodec_send_packet(_decoderContext, packet);
                if (sendResult < 0)
                {
                    frame = new AVFrame();
                    return false;
                }

                int recvRes = ffmpeg.avcodec_receive_frame(_decoderContext, decodedFrame);

                if (recvRes == 0)
                {
                    AVFrame* frameToUse = decodedFrame;
                    if (decodedFrame->hw_frames_ctx != null)
                    {
                        int transferRes = ffmpeg.av_hwframe_transfer_data(hwFrame, decodedFrame, 0);
                        if (transferRes >= 0) frameToUse = hwFrame;
                    }
                    frame = *frameToUse;
                    return true;
                }

                frame = new AVFrame();
                return false;
            }
            finally
            {
                ffmpeg.av_frame_free(&decodedFrame);
                ffmpeg.av_frame_free(&hwFrame);
            }
        }

        /// <summary>
        /// 内部解码方法
        /// </summary>
        bool DecodeData(AVPacket* packet, AVPixelFormat destinationPixelFormat, [NotNullWhen(true)] out byte[]? data, out int width, out int height)
        {
            AVFrame* decodedFrame = ffmpeg.av_frame_alloc();
            AVFrame* hwFrame = ffmpeg.av_frame_alloc();

            try
            {
                int sendResult = ffmpeg.avcodec_send_packet(_decoderContext, packet);
                if (sendResult < 0)
                {
                    data = null;
                    width = height = 0;
                    return false;
                }

                int recvRes = ffmpeg.avcodec_receive_frame(_decoderContext, decodedFrame);

                if (recvRes == 0)
                {
                    AVFrame* frameToUse = decodedFrame;

                    if (decodedFrame->hw_frames_ctx != null)
                    {
                        int transferRes = ffmpeg.av_hwframe_transfer_data(hwFrame, decodedFrame, 0);
                        if (transferRes >= 0) frameToUse = hwFrame;
                    }

                    width = frameToUse->width;
                    height = frameToUse->height;

                    if (width <= 0 || height <= 0)
                    {
                        data = null;
                        width = height = 0;
                        return false;
                    }

                    EnsureConverter(width, height, (AVPixelFormat)frameToUse->format, destinationPixelFormat);

                    if (_converter == null)
                    {
                        data = null;
                        width = height = 0;
                        return false;
                    }

                    var convertedFrame = _converter.Convert(*frameToUse);
                    if ((convertedFrame.width != 0) && (convertedFrame.height != 0))
                    {
                        width = convertedFrame.width;
                        height = convertedFrame.height;
                        data = _converter.ConvertFrame(ref convertedFrame);
                        return true;
                    }
                }

                data = null;
                width = height = 0;
                return false;
            }
            finally
            {
                ffmpeg.av_frame_free(&decodedFrame);
                ffmpeg.av_frame_free(&hwFrame);
            }
        }

        #endregion

        #region 转换器管理

        /// <summary>
        /// 确保像素格式转换器已初始化且参数匹配
        /// </summary>
        private void EnsureConverter(int width, int height, AVPixelFormat srcPixelFormat, AVPixelFormat destinationPixelFormat)
        {
            if (_converter == null || _lastWidth != width || _lastHeight != height || _lastPixelFormat != srcPixelFormat)
            {
                _converter?.Dispose();
                _converter = new VideoFrameConverter(width, height, srcPixelFormat, width, height, destinationPixelFormat);
                _lastWidth = width;
                _lastHeight = height;
                _lastPixelFormat = srcPixelFormat;
            }
        }

        #endregion

        #region 刷新解码器

        /// <summary>
        /// 刷新解码器缓冲区，输出缓存的帧
        /// </summary>
        public void FlushDecoder()
        {
            if (_decoderContext == null) return;

            ffmpeg.avcodec_send_packet(_decoderContext, null);

            AVFrame* frame = ffmpeg.av_frame_alloc();
            try
            {
                while (ffmpeg.avcodec_receive_frame(_decoderContext, frame) >= 0)
                {
                    ffmpeg.av_frame_unref(frame);
                }
            }
            finally
            {
                ffmpeg.av_frame_free(&frame);
            }
        }

        #endregion

        /// <summary>
        /// 释放资源
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            _converter?.Dispose();
            _converter = null;

            DisposeBSFContext();
            DisposeContext();
            DisposeHWContext();
        }

        void DisposeBSFContext()
        {
            if (_bsfContext == null) return;
            var ctx = _bsfContext;
            ffmpeg.av_bsf_free(&ctx);
            _bsfContext = null;
        }

        /// <summary>
        /// 释放解码器上下文
        /// </summary>
        void DisposeContext()
        {
            DisposeBSFContext();
            if (_decoderContext == null) return;
            fixed (AVCodecContext** pCtx = &_decoderContext)
            {
                ffmpeg.avcodec_free_context(pCtx);
            }
            _decoderContext = null;
            _isInitialized = false;
        }

        /// <summary>
        /// 释放硬件加速上下文
        /// </summary>
        void DisposeHWContext()
        {
            if (_hwDeviceContext == null) return;
            var ctx = _hwDeviceContext;
            ffmpeg.av_buffer_unref(&ctx);
            _hwDeviceContext = null;
        }
    }
}