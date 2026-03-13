using FFmpeg.AutoGen;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Runtime.InteropServices;

namespace FFmpegSharp
{
    /// <summary>
    /// 流解码器基类，提供视频流解码的通用功能
    /// </summary>
    /// <remarks>
    /// 封装了 FFmpeg 解码的通用逻辑，包括：
    /// - 解码器上下文管理
    /// - 帧读取和解码
    /// - 像素格式转换
    /// - 资源释放
    /// </remarks>
    public unsafe class StreamDecoder : IDisposable
    {
        internal AVCodecContext* _pCodecContext;
        internal AVFormatContext* _pFormatContext;
        internal AVFrame* _pFrame;
        internal AVPacket* _pPacket;
        internal AVFrame* _receivedFrame;
        internal int _streamIndex;
        internal AVHWDeviceType _hwDeviceType;

        private VideoFrameConverter? _converter;

        internal bool _isDisposed;
        int _lastWidth, _lastHeight;
        private AVPixelFormat _lastPixelFormat;

        public StreamDecoder()
        {
            _pFormatContext = ffmpeg.avformat_alloc_context();
            _receivedFrame = ffmpeg.av_frame_alloc();
            CodecName = "Unknown";
        }

        internal void Init(AVHWDeviceType hwDeviceType)
        {
            AVCodec* codec = null;
            _streamIndex = ffmpeg.av_find_best_stream(_pFormatContext, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, &codec, 0).ThrowExceptionIfError();

            _pCodecContext = ffmpeg.avcodec_alloc_context3(codec);

            if (hwDeviceType != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE) ffmpeg.av_hwdevice_ctx_create(&_pCodecContext->hw_device_ctx, hwDeviceType, null, null, 0).ThrowExceptionIfError();

            ffmpeg.avcodec_parameters_to_context(_pCodecContext, _pFormatContext->streams[_streamIndex]->codecpar).ThrowExceptionIfError();
            ffmpeg.avcodec_open2(_pCodecContext, codec, null).ThrowExceptionIfError();

            CodecID = codec->id;
            CodecName = ffmpeg.avcodec_get_name(codec->id);
            FrameSize = new Size(_pCodecContext->width, _pCodecContext->height);
            PixelFormat = _pCodecContext->pix_fmt;

            var codecpar = _pFormatContext->streams[_streamIndex]->codecpar;
            if (codecpar->extradata != null && codecpar->extradata_size > 0)
            {
                Extradata = new byte[codecpar->extradata_size];
                Marshal.Copy((IntPtr)codecpar->extradata, Extradata, 0, codecpar->extradata_size);
            }

            _pPacket = ffmpeg.av_packet_alloc();
            _pFrame = ffmpeg.av_frame_alloc();
        }

        /// <summary>
        /// 获取当前编解码器ID
        /// </summary>
        public AVCodecID CodecID { get; internal set; }

        /// <summary>
        /// 获取当前编解码器名称
        /// </summary>
        public string CodecName { get; internal set; }

        /// <summary>
        /// 获取视频帧尺寸
        /// </summary>
        public Size FrameSize { get; internal set; }

        /// <summary>
        /// 获取像素格式
        /// </summary>
        public AVPixelFormat PixelFormat { get; internal set; }

        public byte[]? Extradata { get; private set; }

        public bool IsHardwareAccelerated => _hwDeviceType != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;

        /// <summary>
        /// 释放解码器资源
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            _converter?.Dispose();

            var pFrame = _pFrame;
            ffmpeg.av_frame_free(&pFrame);

            var receivedFrame = _receivedFrame;
            ffmpeg.av_frame_free(&receivedFrame);

            var pPacket = _pPacket;
            ffmpeg.av_packet_free(&pPacket);

            AVCodecContext** @avctx = stackalloc[] { _pCodecContext };
            ffmpeg.avcodec_free_context(@avctx);
            var pFormatContext = _pFormatContext;
            ffmpeg.avformat_close_input(&pFormatContext);
        }

        /// <summary>
        /// 尝试解码下一帧，返回原始AVFrame
        /// </summary>
        /// <param name="frame">解码后的视频帧</param>
        /// <returns>解码是否成功，到达流末尾时返回false</returns>
        public bool Try(out AVFrame frame)
        {
            if (_isDisposed)
            {
                frame = new AVFrame();
                return false;
            }

            ffmpeg.av_frame_unref(_pFrame);
            ffmpeg.av_frame_unref(_receivedFrame);
            int error;

            do
            {
                try
                {
                    do
                    {
                        ffmpeg.av_packet_unref(_pPacket);
                        error = ffmpeg.av_read_frame(_pFormatContext, _pPacket);

                        if (error == ffmpeg.AVERROR_EOF)
                        {
                            frame = *_pFrame;
                            OnEnd();
                            return false;
                        }

                        error.ThrowExceptionIfError();
                    } while (_pPacket->stream_index != _streamIndex);
                    ffmpeg.avcodec_send_packet(_pCodecContext, _pPacket).ThrowExceptionIfError();
                }
                finally
                {
                    ffmpeg.av_packet_unref(_pPacket);
                }

                error = ffmpeg.avcodec_receive_frame(_pCodecContext, _pFrame);
            } while (error == ffmpeg.AVERROR(ffmpeg.EAGAIN));

            error.ThrowExceptionIfError();

            if (_pCodecContext->hw_device_ctx != null)
            {
                ffmpeg.av_hwframe_transfer_data(_receivedFrame, _pFrame, 0).ThrowExceptionIfError();
                frame = *_receivedFrame;
            }
            else frame = *_pFrame;

            OnFrame(*_pFrame);

            return true;
        }

        /// <summary>
        /// 尝试获取裸流数据（AVCC）
        /// </summary>
        /// <param name="frame">压缩数据包</param>
        /// <returns>是否成功获取数据</returns>
        public bool TryByte([NotNullWhen(true)] out byte[]? frame)
        {
            if (_isDisposed)
            {
                frame = null;
                return false;
            }

            int error;

            do
            {
                ffmpeg.av_packet_unref(_pPacket);
                error = ffmpeg.av_read_frame(_pFormatContext, _pPacket);
                if (error == ffmpeg.AVERROR_EOF)
                {
                    frame = null;
                    OnEnd();
                    return false;
                }
                if (OnReadFrameError(error)) continue;

                error.ThrowExceptionIfError();
            } while (_pPacket->stream_index != _streamIndex);

            int packetSize = _pPacket->size;
            var videoData = new byte[packetSize];

            Marshal.Copy((IntPtr)_pPacket->data, videoData, 0, packetSize);

            frame = videoData;
            return true;
        }

        /// <summary>
        /// 尝试获取裸流数据包（未解码的压缩数据），包含完整元信息
        /// </summary>
        /// <param name="packetData">压缩数据包及其元信息</param>
        /// <returns>是否成功获取数据</returns>
        public bool TryPacket([NotNullWhen(true)] out PacketData? packetData)
        {
            if (_isDisposed)
            {
                packetData = null;
                return false;
            }

            int error;

            do
            {
                ffmpeg.av_packet_unref(_pPacket);
                error = ffmpeg.av_read_frame(_pFormatContext, _pPacket);

                if (error == ffmpeg.AVERROR_EOF)
                {
                    packetData = null;
                    OnEnd();
                    return false;
                }

                if (OnReadFrameError(error)) continue;

                error.ThrowExceptionIfError();
            } while (_pPacket->stream_index != _streamIndex);

            int packetSize = _pPacket->size;
            var data = new byte[packetSize];
            Marshal.Copy((IntPtr)_pPacket->data, data, 0, packetSize);

            var stream = _pFormatContext->streams[_pPacket->stream_index];
            var mediaType = stream->codecpar->codec_type;
            var isKeyFrame = (_pPacket->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0;

            packetData = new PacketData
            {
                Data = data,
                StreamIndex = _pPacket->stream_index,
                MediaType = mediaType,
                IsKeyFrame = isKeyFrame,
                PTS = _pPacket->pts,
                DTS = _pPacket->dts,
                Duration = _pPacket->duration,
                Size = packetSize,
                Pos = _pPacket->pos,
                TimeBase = new AVRational { num = stream->time_base.num, den = stream->time_base.den },
                CodecId = stream->codecpar->codec_id
            };

            return true;
        }

        /// <summary>
        /// 尝试获取 Annex B 格式的裸流
        /// </summary>
        /// <remarks>
        /// Annex B 格式是 H.264/H.265 的字节流格式，每个 NALU 前有起始码 00 00 00 01。
        /// 对于关键帧，会自动在数据前添加 SPS/PPS（H.264）或 VPS/SPS/PPS（H.265）。
        /// </remarks>
        /// <param name="frame">Annex B 格式的数据包及其元信息</param>
        /// <returns>是否成功获取数据</returns>
        public bool TryAnnexB([NotNullWhen(true)] out byte[]? frame)
        {
            if (_isDisposed)
            {
                frame = null;
                return false;
            }

            int error;

            do
            {
                ffmpeg.av_packet_unref(_pPacket);
                error = ffmpeg.av_read_frame(_pFormatContext, _pPacket);

                if (error == ffmpeg.AVERROR_EOF)
                {
                    frame = null;
                    OnEnd();
                    return false;
                }

                if (OnReadFrameError(error)) continue;

                error.ThrowExceptionIfError();
            } while (_pPacket->stream_index != _streamIndex);

            var stream = _pFormatContext->streams[_pPacket->stream_index];
            var codecId = stream->codecpar->codec_id;
            var isKeyFrame = (_pPacket->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0;

            byte[] data;
            int dataSize;

            if (codecId == AVCodecID.AV_CODEC_ID_H264 || codecId == AVCodecID.AV_CODEC_ID_HEVC) data = ConvertToAnnexB(_pPacket, stream, isKeyFrame, out dataSize);
            else
            {
                dataSize = _pPacket->size;
                data = new byte[dataSize];
                Marshal.Copy((IntPtr)_pPacket->data, data, 0, dataSize);
            }

            frame = data;

            return true;
        }

        /// <summary>
        /// 尝试获取 Annex B 格式的裸流数据包
        /// </summary>
        /// <remarks>
        /// Annex B 格式是 H.264/H.265 的字节流格式，每个 NALU 前有起始码 00 00 00 01。
        /// 对于关键帧，会自动在数据前添加 SPS/PPS（H.264）或 VPS/SPS/PPS（H.265）。
        /// </remarks>
        /// <param name="packetData">Annex B 格式的数据包及其元信息</param>
        /// <returns>是否成功获取数据</returns>
        public bool TryPacketAnnexB([NotNullWhen(true)] out PacketData? packetData)
        {
            if (_isDisposed)
            {
                packetData = null;
                return false;
            }

            int error;

            do
            {
                ffmpeg.av_packet_unref(_pPacket);
                error = ffmpeg.av_read_frame(_pFormatContext, _pPacket);

                if (error == ffmpeg.AVERROR_EOF)
                {
                    packetData = null;
                    OnEnd();
                    return false;
                }

                if (OnReadFrameError(error)) continue;

                error.ThrowExceptionIfError();
            } while (_pPacket->stream_index != _streamIndex);

            var stream = _pFormatContext->streams[_pPacket->stream_index];
            var codecId = stream->codecpar->codec_id;
            var isKeyFrame = (_pPacket->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0;

            byte[] data;
            int dataSize;

            if (codecId == AVCodecID.AV_CODEC_ID_H264 || codecId == AVCodecID.AV_CODEC_ID_HEVC) data = ConvertToAnnexB(_pPacket, stream, isKeyFrame, out dataSize);
            else
            {
                dataSize = _pPacket->size;
                data = new byte[dataSize];
                Marshal.Copy((IntPtr)_pPacket->data, data, 0, dataSize);
            }

            packetData = new PacketData
            {
                Data = data,
                StreamIndex = _pPacket->stream_index,
                MediaType = stream->codecpar->codec_type,
                IsKeyFrame = isKeyFrame,
                PTS = _pPacket->pts,
                DTS = _pPacket->dts,
                Duration = _pPacket->duration,
                Size = dataSize,
                Pos = _pPacket->pos,
                TimeBase = new AVRational { num = stream->time_base.num, den = stream->time_base.den },
                CodecId = codecId
            };

            return true;
        }

        private byte[] ConvertToAnnexB(AVPacket* packet, AVStream* stream, bool isKeyFrame, out int totalSize)
        {
            var codecPar = stream->codecpar;
            var extradata = codecPar->extradata;
            var extradataSize = codecPar->extradata_size;

            var startCode = new byte[] { 0, 0, 0, 1 };

            using var outputStream = new MemoryStream();

            if (isKeyFrame && extradata != null && extradataSize > 0)
            {
                var extraDataBytes = new byte[extradataSize];
                Marshal.Copy((IntPtr)extradata, extraDataBytes, 0, extradataSize);

                if (codecPar->codec_id == AVCodecID.AV_CODEC_ID_H264)
                {
                    if (extradataSize >= 7 && extraDataBytes[0] == 1)
                    {
                        int numSPS = extraDataBytes[5] & 0x1F;
                        int offset = 6;

                        for (int i = 0; i < numSPS && offset + 2 <= extradataSize; i++)
                        {
                            int spsLength = (extraDataBytes[offset] << 8) | extraDataBytes[offset + 1];
                            offset += 2;

                            if (offset + spsLength > extradataSize) break;

                            outputStream.Write(startCode, 0, 4);
                            outputStream.Write(extraDataBytes, offset, spsLength);
                            offset += spsLength;
                        }

                        if (offset < extradataSize)
                        {
                            int numPPS = extraDataBytes[offset];
                            offset++;

                            for (int i = 0; i < numPPS && offset + 2 <= extradataSize; i++)
                            {
                                int ppsLength = (extraDataBytes[offset] << 8) | extraDataBytes[offset + 1];
                                offset += 2;

                                if (offset + ppsLength > extradataSize) break;

                                outputStream.Write(startCode, 0, 4);
                                outputStream.Write(extraDataBytes, offset, ppsLength);
                                offset += ppsLength;
                            }
                        }
                    }
                }
                else if (codecPar->codec_id == AVCodecID.AV_CODEC_ID_HEVC)
                {
                    if (extradataSize >= 23 && (extraDataBytes[0] == 1 || extraDataBytes[0] == 2))
                    {
                        int numOfArrays = extraDataBytes[22];
                        int offset = 23;

                        for (int i = 0; i < numOfArrays && offset + 3 <= extradataSize; i++)
                        {
                            byte arrayCompleteness = (byte)((extraDataBytes[offset] >> 7) & 0x1);
                            byte nalUnitType = (byte)(extraDataBytes[offset] & 0x3F);
                            offset++;

                            int numNalus = (extraDataBytes[offset] << 8) | extraDataBytes[offset + 1];
                            offset += 2;

                            for (int j = 0; j < numNalus && offset + 2 <= extradataSize; j++)
                            {
                                int nalLength = (extraDataBytes[offset] << 8) | extraDataBytes[offset + 1];
                                offset += 2;

                                if (offset + nalLength > extradataSize) break;

                                outputStream.Write(startCode, 0, 4);
                                outputStream.Write(extraDataBytes, offset, nalLength);
                                offset += nalLength;
                            }
                        }
                    }
                }
            }

            int packetSize = packet->size;
            var packetData = new byte[packetSize];
            Marshal.Copy((IntPtr)packet->data, packetData, 0, packetSize);

            int nalLengthSize = 4;
            if (extradata != null && extradataSize > 4)
            {
                var extraDataBytes = new byte[extradataSize];
                Marshal.Copy((IntPtr)extradata, extraDataBytes, 0, extradataSize);
                if (extraDataBytes[0] == 1) nalLengthSize = (extraDataBytes[4] & 0x03) + 1;
            }

            int offset2 = 0;
            while (offset2 < packetSize)
            {
                if (offset2 + nalLengthSize > packetSize) break;

                int nalLength = 0;
                for (int i = 0; i < nalLengthSize; i++)
                {
                    nalLength = (nalLength << 8) | packetData[offset2 + i];
                }
                offset2 += nalLengthSize;

                if (offset2 + nalLength > packetSize) break;

                outputStream.Write(startCode, 0, 4);
                outputStream.Write(packetData, offset2, nalLength);
                offset2 += nalLength;
            }

            totalSize = (int)outputStream.Length;
            return outputStream.ToArray();
        }

        #region RGB输出 (用于GDI播放器渲染)

        /// <summary>
        /// 尝试解码下一帧并转换为RGB格式（BGR24）
        /// </summary>
        /// <param name="rgbData">RGB数据</param>
        /// <param name="width">图像宽度</param>
        /// <param name="height">图像高度</param>
        /// <returns>解码是否成功</returns>
        public bool TryRGB([NotNullWhen(true)] out byte[]? rgbData, out int width, out int height)
        {
            if (Try(out var frame))
            {
                width = frame.width;
                height = frame.height;
                try
                {
                    EnsureConverter(width, height, (AVPixelFormat)frame.format, AVPixelFormat.AV_PIX_FMT_BGR24);

                    if (_converter == null)
                    {
                        rgbData = null;
                        return false;
                    }

                    var convertedFrame = _converter.Convert(frame);
                    rgbData = _converter.ConvertFrame(ref convertedFrame);
                    return true;
                }
                catch
                {
                    rgbData = null;
                    return false;
                }
            }
            rgbData = null;
            width = height = 0;
            return false;
        }

        /// <summary>
        /// 尝试解码下一帧并转换为BGR24格式（等同于TryRGB）
        /// </summary>
        public bool TryBGR24([NotNullWhen(true)] out byte[]? bgrData, out int width, out int height) => TryRGB(out bgrData, out width, out height);

        /// <summary>
        /// 尝试解码下一帧并转换为BGRA格式
        /// </summary>
        /// <param name="bgraData">BGRA数据</param>
        /// <param name="width">图像宽度</param>
        /// <param name="height">图像高度</param>
        /// <returns>解码是否成功</returns>
        public bool TryBGRA([NotNullWhen(true)] out byte[]? bgraData, out int width, out int height)
        {
            if (Try(out var frame))
            {
                width = frame.width;
                height = frame.height;
                try
                {
                    EnsureConverter(width, height, (AVPixelFormat)frame.format, AVPixelFormat.AV_PIX_FMT_BGRA);

                    if (_converter == null)
                    {
                        bgraData = null;
                        return false;
                    }

                    var convertedFrame = _converter.Convert(frame);
                    bgraData = _converter.ConvertFrame(ref convertedFrame);
                    return true;
                }
                catch
                {
                    bgraData = null;
                    return false;
                }
            }
            bgraData = null;
            width = height = 0;
            return false;
        }

        #endregion

        #region YUV输出 (用于WPF类型播放器渲染)

        /// <summary>
        /// 尝试解码下一帧并转换为YUV420P格式
        /// </summary>
        /// <param name="yuvData">YUV420P数据</param>
        /// <param name="width">图像宽度</param>
        /// <param name="height">图像高度</param>
        /// <returns>解码是否成功</returns>
        public bool TryYUV420P([NotNullWhen(true)] out byte[]? yuvData, out int width, out int height)
        {
            if (Try(out var frame))
            {
                width = frame.width;
                height = frame.height;
                try
                {
                    EnsureConverter(width, height, (AVPixelFormat)frame.format, AVPixelFormat.AV_PIX_FMT_YUV420P);

                    if (_converter == null)
                    {
                        yuvData = null;
                        return false;
                    }

                    var convertedFrame = _converter.Convert(frame);
                    yuvData = _converter.ConvertFrame(ref convertedFrame);
                    return true;
                }
                catch
                {
                    yuvData = null;
                    return false;
                }
            }

            yuvData = null;
            width = height = 0;
            return false;
        }

        /// <summary>
        /// 尝试解码下一帧并转换为NV12格式
        /// </summary>
        /// <param name="nv12Data">NV12数据</param>
        /// <param name="width">图像宽度</param>
        /// <param name="height">图像高度</param>
        /// <returns>解码是否成功</returns>
        public bool TryNV12([NotNullWhen(true)] out byte[]? nv12Data, out int width, out int height)
        {
            if (Try(out var frame))
            {
                width = frame.width;
                height = frame.height;
                try
                {
                    EnsureConverter(width, height, (AVPixelFormat)frame.format, AVPixelFormat.AV_PIX_FMT_NV12);

                    if (_converter == null)
                    {
                        nv12Data = null;
                        return false;
                    }

                    var convertedFrame = _converter.Convert(frame);
                    nv12Data = _converter.ConvertFrame(ref convertedFrame);
                    return true;
                }
                catch
                {
                    nv12Data = null;
                    return false;
                }
            }
            nv12Data = null;
            width = height = 0;
            return false;
        }

        /// <summary>
        /// 尝试解码下一帧并转换为YUV格式，返回包含元数据的帧数据对象
        /// </summary>
        /// <param name="frameData">YUV帧数据对象</param>
        /// <returns>解码是否成功</returns>
        public bool TryYUV([NotNullWhen(true)] out YUVFrameData? frameData)
        {
            if (Try(out var frame))
            {
                try
                {
                    EnsureConverter(frame.width, frame.height, (AVPixelFormat)frame.format, AVPixelFormat.AV_PIX_FMT_YUV420P);

                    if (_converter == null)
                    {
                        frameData = null;
                        return false;
                    }

                    var convertedFrame = _converter.Convert(frame);
                    frameData = new YUVFrameData(_converter.ConvertFrame(ref convertedFrame), "YUV420P");
                    frameData.Width = frame.width;
                    frameData.Height = frame.height;
                    frameData.YStride = frame.width;
                    frameData.UStride = frameData.VStride = frame.width / 2;

                    return true;
                }
                catch
                {
                }
            }
            frameData = null;
            return false;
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

        #region 文件信息

        /// <summary>
        /// 获取流的上下文信息（元数据）
        /// </summary>
        /// <returns>元数据键值对字典</returns>
        public IReadOnlyDictionary<string, string> GetContextInfo()
        {
            AVDictionaryEntry* tag = null;
            var result = new Dictionary<string, string>();

            while ((tag = ffmpeg.av_dict_get(_pFormatContext->metadata, "", tag, ffmpeg.AV_DICT_IGNORE_SUFFIX)) != null)
            {
                string key = Marshal.PtrToStringAnsi((IntPtr)tag->key)!, value = Marshal.PtrToStringAnsi((IntPtr)tag->value)!;
                result.Add(key, value);
            }

            return result;
        }

        #endregion

        /// <summary>
        /// 帧解码完成后的回调方法，子类可重写以实现自定义逻辑
        /// </summary>
        /// <param name="frame">解码后的视频帧</param>
        protected virtual void OnFrame(AVFrame frame) { }

        protected virtual void OnEnd() { }

        protected virtual bool OnReadFrameError(int error) => false;
    }

    /// <summary>
    /// YUV帧数据类，包含YUV数据及其元数据
    /// </summary>
    public class YUVFrameData
    {
        /// <summary>
        /// 初始化YUV帧数据
        /// </summary>
        /// <param name="data">YUV数据</param>
        /// <param name="format">像素格式名称</param>
        public YUVFrameData(byte[] data, string format)
        {
            Data = data;
            PixelFormat = format;
        }

        /// <summary>
        /// YUV数据
        /// </summary>
        public byte[] Data { get; set; }

        /// <summary>
        /// 图像宽度
        /// </summary>
        public int Width { get; set; }

        /// <summary>
        /// 图像高度
        /// </summary>
        public int Height { get; set; }

        /// <summary>
        /// Y分量步长
        /// </summary>
        public int YStride { get; set; }

        /// <summary>
        /// U分量步长
        /// </summary>
        public int UStride { get; set; }

        /// <summary>
        /// V分量步长
        /// </summary>
        public int VStride { get; set; }

        /// <summary>
        /// 像素格式名称
        /// </summary>
        public string PixelFormat { get; set; }
    }

    /// <summary>
    /// 裸流数据包信息，包含压缩数据及其元信息
    /// </summary>
    public class PacketData
    {
        /// <summary>
        /// 压缩数据
        /// </summary>
        public byte[] Data { get; set; } = Array.Empty<byte>();

        /// <summary>
        /// 流索引
        /// </summary>
        public int StreamIndex { get; set; }

        /// <summary>
        /// 媒体类型（视频/音频/字幕等）
        /// </summary>
        public AVMediaType MediaType { get; set; }

        /// <summary>
        /// 是否为关键帧（I帧）
        /// </summary>
        public bool IsKeyFrame { get; set; }

        /// <summary>
        /// 显示时间戳（PTS）
        /// </summary>
        public long PTS { get; set; }

        /// <summary>
        /// 解码时间戳（DTS）
        /// </summary>
        public long DTS { get; set; }

        /// <summary>
        /// 数据包时长（以TimeBase为单位）
        /// </summary>
        public long Duration { get; set; }

        /// <summary>
        /// 数据包大小（字节）
        /// </summary>
        public int Size { get; set; }

        /// <summary>
        /// 数据在文件中的位置
        /// </summary>
        public long Pos { get; set; }

        /// <summary>
        /// 时间基
        /// </summary>
        public AVRational TimeBase { get; set; }

        /// <summary>
        /// 编解码器ID
        /// </summary>
        public AVCodecID CodecId { get; set; }

        /// <summary>
        /// 获取时间戳（秒）
        /// </summary>
        public double TimestampSeconds => TimeBase.den != 0 ? PTS * (double)TimeBase.num / TimeBase.den : 0;

        /// <summary>
        /// 获取时长（秒）
        /// </summary>
        public double DurationSeconds => TimeBase.den != 0 ? Duration * (double)TimeBase.num / TimeBase.den : 0;

        /// <summary>
        /// 获取媒体类型描述
        /// </summary>
        public string MediaTypeDescription => MediaType switch
        {
            AVMediaType.AVMEDIA_TYPE_VIDEO => "Video",
            AVMediaType.AVMEDIA_TYPE_AUDIO => "Audio",
            AVMediaType.AVMEDIA_TYPE_SUBTITLE => "Subtitle",
            AVMediaType.AVMEDIA_TYPE_DATA => "Data",
            AVMediaType.AVMEDIA_TYPE_ATTACHMENT => "Attachment",
            _ => "Unknown"
        };
    }
}