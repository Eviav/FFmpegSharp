using FFmpeg.AutoGen;
using FFmpegSharp;

namespace RawDecoderExample
{
    class Program
    {
        static void Main(string[] args)
        {
            FFmpeg.AutoGen.ffmpeg.RootPath = "../../../../FFmpeg/";
            Console.WriteLine("RawDecoder示例");
            Console.WriteLine("==============");

            Console.WriteLine("RawDecoder用于解码自定义数据流，支持AVCC和Annex B格式");
            Console.WriteLine("\n示例功能:");
            Console.WriteLine("1. 初始化RawDecoder");
            Console.WriteLine("2. 设置extradata（SPS/PPS数据）");
            Console.WriteLine("3. 测试解码功能");

            try
            {
                // 初始化RawDecoder
                using var decoder = new RawDecoder();
                Console.WriteLine("\n1. 初始化RawDecoder成功");

                // 模拟SPS/PPS数据（实际应用中需要从实际数据源获取）
                // 这里使用一些假数据作为示例
                byte[] spsPpsData = new byte[] {
                    0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1E,
                    0x96, 0x53, 0x00, 0x80, 0x00, 0x00, 0x03, 0x00,
                    0x04, 0x00, 0x00, 0x03, 0x00, 0xF0, 0x3C, 0x60,
                    0x00, 0x00, 0x00, 0x01, 0x68, 0xCE, 0x38, 0x80
                };

                // 设置extradata
                decoder.SetExtradata(spsPpsData);
                Console.WriteLine("2. 设置extradata成功");

                // 模拟H.264数据（实际应用中需要从实际数据源获取）
                byte[] h264Data = new byte[] {
                    0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x21,
                    0xA0, 0x14, 0x01, 0x00, 0x00, 0x03, 0x00, 0x32
                };

                Console.WriteLine("3. 测试解码功能:");

                // 测试解码为RGB24格式
                Console.WriteLine("   测试解码为RGB24格式:");
                bool result = decoder.TryDecodeRGB24(AVCodecID.AV_CODEC_ID_H264, h264Data, out var rgb, out var width, out var height);
                Console.WriteLine($"   解码结果: {result}");
                if (result)
                {
                    Console.WriteLine($"   分辨率: {width}x{height}");
                    Console.WriteLine($"   RGB数据大小: {rgb?.Length ?? 0} 字节");
                }

                // 测试解码为YUV格式
                Console.WriteLine("   测试解码为YUV格式:");
                result = decoder.TryDecodeoYUV(AVCodecID.AV_CODEC_ID_H264, h264Data, out var yuv, out width, out height);
                Console.WriteLine($"   解码结果: {result}");
                if (result)
                {
                    Console.WriteLine($"   分辨率: {width}x{height}");
                    Console.WriteLine($"   YUV数据大小: {yuv?.Length ?? 0} 字节");
                }

                // 测试解码为原始AVFrame
                Console.WriteLine("   测试解码为原始AVFrame:");
                result = decoder.TryDecode(AVCodecID.AV_CODEC_ID_H264, h264Data, out var frame);
                Console.WriteLine($"   解码结果: {result}");
                if (result)
                {
                    Console.WriteLine($"   分辨率: {frame.width}x{frame.height}");
                    Console.WriteLine($"   像素格式: {frame.format}");
                }

                Console.WriteLine("\n4. 测试硬件加速:");
                Console.WriteLine($"   当前是否启用硬件加速: {decoder.IsHardwareAccelerated}");

                // 测试刷新解码器
                Console.WriteLine("   测试刷新解码器:");
                decoder.FlushDecoder();
                Console.WriteLine("   刷新解码器成功");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"错误: {ex.Message}");
            }

            Console.WriteLine("\n按任意键退出...");
            Console.ReadKey();
        }
    }
}