using System.Globalization;
using System.Text;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 座位表 CSV 导出（纯函数）：由传入的教室对象生成全部行，界面在快照预览时传入预览布局，
    /// 确保导出的内容与座位图当前显示一致。字段转义统一复用 ClipboardText.CsvField，
    /// 性别与班干部文案取 RosterText，与学生名单 CSV 同一口径。
    /// </summary>
    public static class SeatingCsvExporter
    {
        public const string Header = "排,列,姓名,学号,性别,身高(cm),视力,小组,班干部,成绩,备注";

        public static string BuildCsv(Classroom room)
        {
            StringBuilder sb = new();
            sb.AppendLine(Header);
            if (room == null || room.Seats == null) return sb.ToString();
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat == null) continue;
                    Student s = seat.Student;
                    // 停用的空座位不导出；停用座位上仍有人时照样导出，避免静默丢人。
                    if (s == null && !seat.IsActive) continue;
                    sb.Append((r + 1).ToString(CultureInfo.InvariantCulture))
                      .Append(',').Append((c + 1).ToString(CultureInfo.InvariantCulture)).Append(',');
                    if (s == null)
                    {
                        // 前缀已占用“排,列”两列，中间 8 列留空，最后在备注列标注空座。
                        sb.AppendLine(",,,,,,,,空座");
                        continue;
                    }
                    string notes = s.Notes ?? "";
                    if (!seat.IsActive)
                        notes = notes.Length == 0 ? "座位已停用" : notes + "；座位已停用";
                    sb.Append(ClipboardText.CsvField(s.Name)).Append(',')
                      .Append(ClipboardText.CsvField(s.StudentNumber)).Append(',')
                      .Append(s.HasGender ? RosterText.GenderText(s.Gender) : "").Append(',')
                      .Append(s.HasHeight ? s.Height.ToString(CultureInfo.InvariantCulture) : "").Append(',')
                      .Append(ClipboardText.CsvField(s.VisionText)).Append(',')
                      .Append(ClipboardText.CsvField(s.Group)).Append(',')
                      .Append(RosterText.LeaderText(s.IsLeader)).Append(',')
                      .Append(ClipboardText.CsvField(s.GradeText)).Append(',')
                      .Append(ClipboardText.CsvField(notes)).AppendLine();
                }
            }
            return sb.ToString();
        }
    }
}
