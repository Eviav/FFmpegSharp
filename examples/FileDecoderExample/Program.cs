using FFmpegSharp;

namespace FileDecoderExample
{
    class Program
    {
        static void Main(string[] args)
        {
            FFmpeg.AutoGen.ffmpeg.RootPath = "../../../../FFmpeg/";
            Console.WriteLine("FileDecoder示例");
            Console.WriteLine("================");

            var videoPath = GetPara(args);
            if (videoPath == null)
            {
                Console.WriteLine("请提供视频文件路径作为参数");
                Console.WriteLine("例如: FileDecoderExample.exe video.mp4");
                return;
            }

            try
            {
                Console.WriteLine($"正在打开视频文件: {videoPath}");

                using var stream = new FileDecoder(videoPath);
                using var decoder = new RawDecoder();

                // 获取视频信息
                var info = stream.GetVideoInfo();
                Console.WriteLine("视频信息:");
                Console.WriteLine($"  编码: {info.CodecName}");
                Console.WriteLine($"  分辨率: {info.Width}x{info.Height}");
                Console.WriteLine($"  时长: {info.Duration}");
                Console.WriteLine($"  帧率: {info.FrameRate:F2} fps");
                Console.WriteLine($"  总帧数: {info.TotalFrames}");
                Console.WriteLine($"  像素格式: {info.PixelFormat}");
                Console.WriteLine($"  硬件加速: {info.IsHardwareAccelerated}");

                // 设置
                decoder.SetExtradata(stream.Extradata);

                // 测试定位功能
                Console.WriteLine("\n测试定位功能:");

                // 定位到10秒位置
                bool seekResult = stream.Seek(TimeSpan.FromSeconds(10));
                Console.WriteLine($"定位到10秒: {seekResult}");

                // 定位到50%位置
                seekResult = stream.SeekToPercentage(0.5);
                Console.WriteLine($"定位到50%: {seekResult}");

                // 开始解码几帧
                Console.WriteLine("\n开始解码测试:");
                int frameCount = 0;
                int maxFrames = 5;

                while (stream.Try(out var frame) && frameCount < maxFrames)
                {
                    Console.WriteLine($"解码帧 {frameCount + 1}: {frame.width}x{frame.height}");
                    frameCount++;
                }

                Console.WriteLine($"\n成功解码 {frameCount} 帧");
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
                Console.WriteLine("请输入视频文件路径：");
                return Console.ReadLine();
            }
            return string.Join(" ", args);
        }
    }
}