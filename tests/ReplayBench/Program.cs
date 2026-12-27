using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameAgent.Session;
using GameAgent.Vision;

namespace GameAgent.ReplayBench;

internal sealed record Manifest(bool Synthetic, Segment[] Segments);
internal sealed record Segment(Annotation[] Frames);
internal sealed record Annotation(string File, long TimestampMs, double[]? Truth);

internal static class Program
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Sample(bool Synthetic, int Segment, int Frame, long TimestampMs, string Result, double? Iou,
        double ProcessingMs, double CpuMs);

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is not ["--example" or "--run", _])
        {
            Console.Error.WriteLine("Usage: ReplayBench (--example | --run) <absolute-local-folder>");
            return 2;
        }
        int segment = 0, frame = 0;
        try
        {
            using var folder = new LocalFolder(args[1], args[0] == "--example");
            if (args[0] == "--example")
            {
                Images.WriteExample(folder);
                Console.WriteLine("已生成合成示例，请用 --run 指定同一目录。");
                return 0;
            }
            using var manifest = folder.Read("annotations.json");
            var data = JsonSerializer.Deserialize<Manifest>(manifest, Json)
                ?? throw new InvalidDataException("缺少标注。");
            if (data.Segments.Length == 0 || data.Segments.Sum(s => (long)(s?.Frames.Length ?? 0)) > 200000)
                throw new InvalidDataException("需要至少一段回放，总计不超过 200000 帧。");

            var samples = new List<Sample>();
            var reports = new List<object>();
            using var process = Process.GetCurrentProcess();
            using var session = new TrackingSession(new TargetTracker());
            int complete = 0, visible = 0, hits = 0, stale = 0, interrupted = 0, cleared = 0;
            long? maxClearMediaMs = null;
            foreach (var clip in data.Segments)
            {
                segment++;
                frame = 0;
                if (clip is null || clip.Frames.Length < 2)
                    throw new InvalidDataException("每段至少提供初始化帧和一个可见评测帧。");
                session.Clear(forgetFrames: true);
                int first = samples.Count, correct = 0, missed = 0, wrong = 0, hidden = 0, residual = 0;
                long previous = -1, hiddenAt = -1;
                bool seeded = false, marked = false;
                string clearance = "notObserved";
                long? clearMediaMs = null;
                double clearProcessing = 0, clearCpu = 0, overlap = 0;
                foreach (var annotation in clip.Frames)
                {
                    frame++;
                    if (annotation is null || annotation.TimestampMs <= previous)
                        throw new InvalidDataException("时间戳应为非负、严格递增的毫秒数。");
                    previous = annotation.TimestampMs;
                    Region? truth = Box(annotation.Truth);
                    if ((frame <= 2 && truth is null) || (hidden > 0 && truth is not null))
                        throw new InvalidDataException("每段从连续可见帧开始，遮挡后再次框选请另起一段。");
                    var input = Images.Read(folder, annotation);
                    if (truth is null && hidden == 0)
                    {
                        hiddenAt = previous;
                        clearance = marked ? "uncleared" : "alreadyLost";
                    }

                    var cpu = process.TotalProcessorTime;
                    long stamp = Stopwatch.GetTimestamp();
                    if (!session.Push(input))
                        throw new InvalidDataException("会话拒收了当前帧。");
                    if (frame == 1)
                        seeded = session.Mark(session.Snapshot(), truth!.Value);
                    var target = session.Snapshot().Target;
                    double elapsed = Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
                    double cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
                    marked = target.HasValue;

                    string result;
                    double? iou = null;
                    if (frame == 1)
                        result = seeded ? "seed" : "seedFailed";
                    else if (truth is { } expected)
                    {
                        iou = target is { } box ? IoU(box, expected) : 0;
                        overlap += iou.Value;
                        if (!marked) { result = "miss"; missed++; }
                        else if (iou >= .5) { result = "hit"; correct++; }
                        else { result = "wrong"; wrong++; }
                    }
                    else
                    {
                        hidden++;
                        result = marked ? "stale" : "empty";
                        if (marked)
                            residual++;
                        if (clearance == "uncleared")
                        {
                            clearProcessing += elapsed;
                            clearCpu += cpuMs;
                            if (!marked)
                            {
                                clearance = "cleared";
                                clearMediaMs = previous - hiddenAt;
                            }
                        }
                    }
                    samples.Add(new(data.Synthetic, segment, frame, previous, result, iou, elapsed, cpuMs));
                }
                int scored = correct + missed + wrong;
                var updates = samples.GetRange(first + 1, scored);
                var times = updates.Select(x => x.ProcessingMs).Order().ToArray();
                reports.Add(new
                {
                    segment, data.Synthetic, frames = frame, seeded, visible = scored, hits = correct,
                    missed, wrong, success = (double)correct / scored, meanIou = overlap / scored,
                    allVisibleHit = correct == scored, hidden, stale = residual, clearance, clearMediaMs,
                    clearProcessingMs = clearMediaMs.HasValue ? clearProcessing : (double?)null,
                    clearCpuMs = clearMediaMs.HasValue ? clearCpu : (double?)null,
                    seedProcessingMs = samples[first].ProcessingMs,
                    meanUpdateMs = times.Average(), p95UpdateMs = times[(int)Math.Ceiling(.95 * scored) - 1],
                    maxUpdateMs = times[^1], updateCpuMs = updates.Sum(x => x.CpuMs)
                });
                if (correct == scored)
                    complete++;
                if (clearance is "cleared" or "uncleared")
                    interrupted++;
                if (clearMediaMs.HasValue)
                {
                    cleared++;
                    maxClearMediaMs = Math.Max(maxClearMediaMs ?? 0, clearMediaMs.Value);
                }
                visible += scored;
                hits += correct;
                stale += residual;
            }

            // Only emit numeric measurements after every input has passed validation.
            string id = $"replay-{Guid.NewGuid():N}";
            WriteRows(folder, id + ".frames.jsonl", samples);
            WriteRows(folder, id + ".segments.jsonl", reports);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                id, data.Synthetic, segments = segment, complete, segmentSuccess = (double)complete / segment,
                frames = samples.Count, visible, hits, frameSuccess = (double)hits / visible, stale,
                interrupted, cleared, maxClearMediaMs
            }, Json));
            return 0;
        }
        catch (Exception e)
        {
            string message = e is InvalidDataException ? e.Message : e.GetType().Name;
            Console.Error.WriteLine($"第 {segment} 段第 {frame} 帧，回放失败。{message}");
            return 2;
        }
    }

    private static void WriteRows<T>(LocalFolder folder, string name, IEnumerable<T> rows)
    {
        using var writer = new StreamWriter(folder.Create(name));
        foreach (var row in rows)
            writer.WriteLine(JsonSerializer.Serialize(row, Json));
    }

    private static Region? Box(double[]? values)
    {
        if (values is null)
            return null;
        if (values is not [var x, var y, var w, var h] || !(x >= 0 && y >= 0 && w > 0 && h > 0 &&
            x + w <= 1.000000001 && y + h <= 1.000000001))
            throw new InvalidDataException("truth 应为画面内的归一化 [x,y,w,h] 或 null。");
        return new Region(x, y, w, h);
    }

    private static double IoU(Region a, Region b)
    {
        double w = Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X));
        double h = Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
        return Math.Clamp(w * h / (a.Width * a.Height + b.Width * b.Height - w * h), 0, 1);
    }
}
