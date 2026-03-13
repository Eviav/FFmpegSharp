using FFmpegSharp;

namespace UrlDecoderExample
{
    class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("UrlDecoder示例");
            Console.WriteLine("==============");
            FFmpeg.AutoGen.ffmpeg.RootPath = "../../../../FFmpeg/";

            var streamUrl = GetPara(args);
            if (streamUrl == null)
            {
                Console.WriteLine("请提供网络流地址作为参数");
                Console.WriteLine("例如: UrlDecoderExample.exe rtmp://example.com/live/stream");
                Console.WriteLine("支持的协议: rtmp, rtsp, srt, http等");
                return;
            }

            try
            {
                Console.WriteLine($"正在连接网络流: {streamUrl}");

                using var stream = new UrlDecoder(streamUrl);
                using var decoder = new RawDecoder();

                // 设置 Extradata 用于解码 AVCC
                decoder.SetExtradata(stream.Extradata);

                Console.WriteLine($"连接成功，编解码器: {stream.CodecName}");
                Console.WriteLine("开始接收和解码流...");
                Console.WriteLine("按ESC键退出");

                int frameCount = 0;
                DateTime startTime = DateTime.Now;

                // 持续解码
                while (true)
                {
                    // 检查是否按下ESC键
                    if (Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.Escape)
                    {
                        break;
                    }

                    if (stream.Try(out var frame))
                    {
                        frameCount++;
                        TimeSpan elapsed = DateTime.Now - startTime;
                        double fps = frameCount / elapsed.TotalSeconds;

                        // 每10帧输出一次信息
                        if (frameCount % 10 == 0)
                        {
                            Console.WriteLine($"解码帧 {frameCount}: {frame.width}x{frame.height}, FPS: {fps:F2}");
                        }
                    }
                    else
                    {
                        // 解码失败，短暂休息
                        Thread.Sleep(10);
                    }
                }

                Console.WriteLine($"\n解码结束，共解码 {frameCount} 帧");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"错误: {ex.Message}");
            }

            Console.WriteLine("\n按任意键退出...");
            Console.ReadKey();
        }

        static string? GetPara(string[] args)
        {
            if (args.Length == 0)
            {
                Console.WriteLine("请输入网络流地址：");
                return Console.ReadLine();
            }
            return string.Join(" ", args);
        }
    }
}