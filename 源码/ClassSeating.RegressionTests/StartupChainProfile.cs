// 只读启动与文件链路性能分析入口（--profile-startup-chain）：固定构造数据，测量大班级
// .seat 的保存、载入、同一文件重复载入、自动保存溯源回读与设置文件往返的耗时与分配。
// 不启动 GUI、不写用户数据目录（临时文件仅写入 %TEMP%\ClassSeating.RegressionTests\chain-*，
// 结束即删除）、不改变 .seat 格式、载入结果与任何输出口径；输出为固定标签 + 内容哈希。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;
using ClassSeating.WinUI.Models;

internal static class StartupChainProfile
{
    private static string _root = "";

    public static int Run(string filter)
    {
        _root = Path.Combine(Path.GetTempPath(), "ClassSeating.RegressionTests",
            "chain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        try
        {
            List<(string Name, StatsScaleProfile.Scenario Sc)> scenarios =
            [
                ("C1-60-8x8-6s-10r", StatsScaleProfile.Build(60, 8, 8, 6, 10)),
                ("C2-360-20x18-61s-50r", StatsScaleProfile.Build(360, 20, 18, 60, 50)),
                ("C3-3600-60x60-61s-50r", StatsScaleProfile.Build(3600, 60, 60, 60, 50))
            ];
            foreach (var entry in scenarios)
            {
                if (!string.IsNullOrEmpty(filter)
                    && entry.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                Profile(entry.Name, entry.Sc);
            }
            ProfileSettings();
            return 0;
        }
        finally
        {
            try { Directory.Delete(_root, true); } catch { }
        }
    }

    private static void Profile(string name, StatsScaleProfile.Scenario sc)
    {
        ClassGroup group = BuildGroup(sc);
        string path = Path.Combine(_root, name + ".seat");
        var saveM = Measure(() =>
        {
            if (File.Exists(path)) File.Delete(path);
            if (!ClassFileService.Save(group, path))
                throw new InvalidOperationException("保存失败：" + path);
            return (new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture), null);
        });
        var loadM = Measure(() =>
        {
            ClassGroup loaded = ClassFileService.Load(path);
            return (Signature(loaded), (object)loaded);
        });
        // 打开班级链路会先验证文件可读、再在载入标签页时解析同一文件（MainWindow.OpenFileCoreAsync）。
        var twiceM = Measure(() =>
        {
            ClassGroup first = ClassFileService.Load(path);
            ClassGroup second = ClassFileService.Load(path);
            return (Signature(first) + "|" + Signature(second), (object)second);
        });
        var provenanceM = Measure(() =>
        {
            AutoSaveMetadata meta = new()
            {
                ClassId = group.Id,
                TabId = "tab-chain",
                SourcePath = path,
                Revision = 7,
                SavedUtc = new DateTime(2026, 12, 19, 9, 30, 0, DateTimeKind.Utc)
            };
            AutoSaveProvenance.Write(path, meta);
            AutoSaveMetadata read = AutoSaveProvenance.Read(path);
            string hash = AutoSaveProvenance.ComputeContentHash(path);
            return ((read?.ClassId ?? "-") + "|" + (read?.TabId ?? "-") + "|"
                + (read == null ? "-" : read.Revision.ToString(CultureInfo.InvariantCulture))
                + "|" + (read?.ContentHash ?? "-") + "|" + (hash ?? "-"), null);
        });

        Console.WriteLine("CHAIN\t" + name
            + "\tN=" + sc.Students.Count
            + "\tR=" + sc.Room.Rows + "x" + sc.Room.Columns
            + "\tRules=" + group.Rules.Count
            + "\tSnaps=" + group.Snapshots.Count
            + "\tBytes=" + saveM.Value
            + "\tSaveMs=" + Fmt(saveM.Ms)
            + "\tSaveAllocKB=" + Fmt(saveM.AllocKB)
            + "\tLoadMs=" + Fmt(loadM.Ms)
            + "\tLoadAllocKB=" + Fmt(loadM.AllocKB)
            + "\tTwiceMs=" + Fmt(twiceM.Ms)
            + "\tTwiceAllocKB=" + Fmt(twiceM.AllocKB)
            + "\tProvMs=" + Fmt(provenanceM.Ms)
            + "\tProvAllocKB=" + Fmt(provenanceM.AllocKB)
            + "\tLoadSig=" + Fnv(loadM.Value)
            + "\tTwiceSig=" + Fnv(twiceM.Value)
            + "\tProvSig=" + Fnv(provenanceM.Value)
            + "\tWarnSig=" + WarningSignature(loadM.Tag)
            + "\tHeapMB=" + (GC.GetTotalMemory(false) / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture));
    }

    private static void ProfileSettings()
    {
        string path = Path.Combine(_root, "settings-chain.ini");
        var settingsM = Measure(() =>
        {
            AppSettings settings = new();
            settings.AddRecentFile(@"C:\ClassSeating\链路样本一.seat");
            settings.AddRecentFile(@"C:\ClassSeating\链路样本二.seat");
            if (!AppSettings.Save(settings, path)) throw new InvalidOperationException("设置写入失败");
            AppSettings read = AppSettings.Load(path);
            List<string> recent = read.GetRecentFiles();
            StringBuilder sb = new();
            sb.Append(read.AutoSaveEnabled ? '1' : '0').Append('|')
                .Append(read.MaxUndoSteps).Append('|')
                .Append(read.MaxSnapshots).Append('|')
                .Append(read.ThemeMode).Append('|')
                .Append(read.AutoSaveIntervalSeconds).Append('|')
                .Append(recent.Count);
            foreach (string item in recent) sb.Append(';').Append(item);
            return (sb.ToString(), null);
        });
        Console.WriteLine("CHAIN\tSET-settings"
            + "\tBytes=" + new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture)
            + "\tSaveLoadMs=" + Fmt(settingsM.Ms)
            + "\tSaveLoadAllocKB=" + Fmt(settingsM.AllocKB)
            + "\tSetSig=" + Fnv(settingsM.Value));
    }

    private static ClassGroup BuildGroup(StatsScaleProfile.Scenario sc)
    {
        for (int i = 0; i < sc.Snapshots.Count; i++)
        {
            // 快照构造自带随机 Id，这里统一成固定 Id，保证同一份文件内容与签名可复现。
            sc.Snapshots[i].Id = "snap" + i.ToString("000");
        }
        return new ClassGroup
        {
            Id = "chain-class",
            Name = "链路诊断班级",
            Grade = "测试年级",
            CreateTime = new DateTime(2026, 12, 19, 9, 0, 0),
            LastModifyTime = new DateTime(2026, 12, 19, 9, 0, 0),
            Students = sc.Students,
            Classroom = sc.Room,
            Rules = sc.Rules,
            Snapshots = sc.Snapshots,
            CurrentSnapshotIndex = 0
        };
    }

    /// <summary>
    /// 载入结果的紧凑等价签名：班级/学生/规则/快照逐条内容参与哈希，输出一致则哈希一致。
    /// 只做一次遍历且不在热循环里分配字符串，避免测量本身淹没被测代码。
    /// </summary>
    private static string Signature(ClassGroup cls)
    {
        Hasher h = new();
        h.Mix(cls.Name);
        h.Mix(cls.Grade);
        Classroom room = cls.Classroom;
        h.Mix(room?.Rows ?? -1);
        h.Mix(room?.Columns ?? -1);
        h.Mix(room?.HasDeskmates == true ? 1 : 0);
        h.Mix(room?.StudentsPerDesk ?? 0);
        int occupied = 0;
        Dictionary<string, int> indexes = new(StringComparer.Ordinal);
        foreach (Student s in cls.Students)
        {
            if (!string.IsNullOrEmpty(s.Id) && !indexes.ContainsKey(s.Id)) indexes[s.Id] = indexes.Count;
        }
        if (room != null)
        {
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat == null || !seat.IsActive || seat.Student == null) continue;
                    occupied++;
                    h.Mix(Index(indexes, seat.Student.Id));
                    h.Mix(r);
                    h.Mix(c);
                }
            }
        }
        h.Mix(cls.Students.Count);
        h.Mix(occupied);
        foreach (Student s in cls.Students)
        {
            h.Mix(s.Id + ":" + s.Name + ":" + s.Gender + ":" + s.Group + ":" + s.Notes + ":"
                + s.Vision.ToString("0.###", CultureInfo.InvariantCulture) + ":"
                + s.Height.ToString(CultureInfo.InvariantCulture) + ":"
                + s.Grade.ToString(CultureInfo.InvariantCulture) + ":"
                + (s.IsLeader ? "L" : "-") + ":" + s.CustomProperties.Count);
        }
        foreach (SeatingRule rule in cls.Rules)
        {
            StringBuilder rp = new();
            rp.Append(rule.Id).Append(':').Append(rule.Name).Append(':').Append(rule.RuleType)
                .Append(':').Append(rule.Priority).Append(':').Append(rule.IsEnabled ? '1' : '0')
                .Append(':').Append(rule.StudentSelector).Append(':').Append(rule.StudentSelectorValue)
                .Append(':').Append(rule.SeatRange).Append(':').Append(rule.SeatRangeValue)
                .Append(':').Append(rule.FolderId ?? "-")
                .Append(':').Append(rule.ChildRuleIds?.Count ?? 0)
                .Append(':').Append(rule.StudentIds?.Count ?? 0)
                .Append(':').Append(rule.HistoryCompareCount);
            if (rule.Parameters != null)
            {
                List<string> keys = new(rule.Parameters.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (string key in keys) rp.Append('~').Append(key).Append('=').Append(rule.Parameters[key]);
            }
            h.Mix(rp.ToString());
        }
        h.Mix(cls.RuleFolders?.Count ?? 0);
        if (cls.RuleFolders != null)
        {
            foreach (RuleFolder folder in cls.RuleFolders)
                h.Mix((folder?.Id ?? "-") + "#" + (folder?.Name ?? "-") + "#" + (folder?.ParentId ?? "-"));
        }
        foreach (SeatingSnapshot snap in cls.Snapshots)
        {
            long rowSum = 0;
            long colSum = 0;
            long idSum = 0;
            foreach (StudentSeatPair pair in snap.Assignments)
            {
                if (pair == null) continue;
                rowSum += pair.Row;
                colSum += pair.Column;
                idSum += Index(indexes, pair.StudentId);
            }
            h.Mix(snap.Id + "#" + snap.Name + "#" + snap.Assignments.Count + "#"
                + rowSum + "#" + colSum + "#" + snap.TotalScore + "#" + idSum + "#"
                + (snap.InactiveSeats?.Count ?? 0));
        }
        h.Mix(cls.CurrentSnapshotIndex);
        return h.Hex();
    }

    private static long Index(Dictionary<string, int> indexes, string id)
    {
        if (string.IsNullOrEmpty(id)) return -1;
        return indexes.TryGetValue(id, out int value) ? value : -2;
    }

    private static string WarningSignature(object loaded)
    {
        ClassGroup cls = loaded as ClassGroup;
        if (cls?.LoadWarnings == null) return "none";
        StringBuilder sb = new();
        sb.Append(cls.LoadWarnings.Count);
        foreach (string warning in cls.LoadWarnings) sb.Append(';').Append(warning);
        return Fnv(sb.ToString());
    }

    /// <summary>FNV-1a 累加器（字符串与整数共用，避免热循环分配）。</summary>
    private struct Hasher
    {
        private ulong _hash;

        public void Mix(string text)
        {
            if (_hash == 0) _hash = 1469598103934665603UL;
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            foreach (byte b in bytes)
            {
                _hash ^= b;
                _hash *= 1099511628211UL;
            }
            _hash ^= 0xFF;
            _hash *= 1099511628211UL;
        }

        public void Mix(long value)
        {
            Mix(value.ToString(CultureInfo.InvariantCulture));
        }

        public string Hex()
        {
            if (_hash == 0) _hash = 1469598103934665603UL;
            return _hash.ToString("X16", CultureInfo.InvariantCulture);
        }
    }

    private static string Fmt(double value)
    {
        return value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static string Fnv(string text)
    {
        ulong hash = 1469598103934665603UL;
        byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
        foreach (byte b in bytes)
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return hash.ToString("X16", CultureInfo.InvariantCulture);
    }

    private sealed class Sample
    {
        public double Ms;
        public double AllocKB;
        public string Value;
        public object Tag;
    }

    private static Sample Measure(Func<(string Value, object Tag)> action)
    {
        action();
        double best = double.MaxValue;
        Sample result = new();
        for (int i = 0; i < 3; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            (string value, object tag) = action();
            sw.Stop();
            long after = GC.GetAllocatedBytesForCurrentThread();
            if (sw.Elapsed.TotalMilliseconds >= best) continue;
            result.Ms = sw.Elapsed.TotalMilliseconds;
            result.AllocKB = (after - before) / 1024.0;
            result.Value = value;
            result.Tag = tag;
            best = result.Ms;
        }
        return result;
    }
}
