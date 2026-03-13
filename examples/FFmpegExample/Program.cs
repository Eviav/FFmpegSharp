namespace FFmpegExample
{
    internal class Program
    {
        static void Main(string[] args)
        {
            FFmpeg.AutoGen.ffmpeg.RootPath = "../../../../FFmpeg/";
            Console.WriteLine("FFmpegExample");
            Console.WriteLine("================");

            var hardwares = FFmpegSharp.Helper.GetBestAvailableHardwareDeviceType();
            var rtmp = "rtmp://liteavapp.qcloud.com/live/liteavdemoplayerstreamid";
            Console.WriteLine("Test RTMP：" + rtmp);
            DecoderAnnexB(rtmp, hardwares);
            Decoder(rtmp);
        }

        static int max = 100;
        static void Decoder(string rtmp)
        {
            Console.WriteLine("Decoder RTMP AVCC");
            Console.WriteLine("================");
            using (var stream = new FFmpegSharp.UrlDecoder(rtmp))
            using (var decoder = new FFmpegSharp.RawDecoder())
            {
                decoder.SetExtradata(stream.Extradata);
                Console.WriteLine("CodecName：" + stream.CodecName);
                int index = 0;
                while (true)
                {
                    if (stream.TryByte(out var frame))
                    {
                        string hex = Convert.ToHexString(frame, 0, 4);
                        Console.WriteLine(hex);
                        if (decoder.TryDecode(stream.CodecID, frame, out var f))
                        {
                            Console.WriteLine(index + " " + f.width + "×" + f.height);
                        }
                        if (decoder.TryDecodeRGB24(stream.CodecID, frame, out var rgb, out int w, out int h))
                        {
                            Console.WriteLine(index + " " + w + "×" + h);
                        }
                        else
                        {

                        }
                        index++;
                        if (index > max) return;
                    }
                }
            }
        }

        /// <summary>
        /// 解码裸流 AnnexB （无需设置 SetExtradata）
        /// </summary>
        /// <param name="rtmp"></param>
        /// <param name="hwDeviceType"></param>
        static void DecoderAnnexB(string rtmp, FFmpeg.AutoGen.AVHWDeviceType hwDeviceType)
        {
            Console.WriteLine("Decoder RTMP AnnexB");
            using (var stream = new FFmpegSharp.UrlDecoder(rtmp, hwDeviceType))
            using (var decoder = new FFmpegSharp.RawDecoder(hwDeviceType))
            {
                Console.WriteLine("CodecName：" + stream.CodecName);
                int index = 0;
                while (true)
                {
                    if (stream.TryPacketAnnexB(out var frame))
                    {
                        string hex = Convert.ToHexString(frame.Data, 0, 4);
                        Console.WriteLine(hex);
                        if (decoder.TryDecodeRGB24(stream.CodecID, frame.Data, out var rgb, out int w, out int h))
                        {
                            Console.WriteLine(index + " " + w + "×" + h);
                        }
                        else
                        {

                        }
                        index++;
                        if (index > max) return;
                    }
                }
            }
        }
    }
}