using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.Services
{
    /// <summary>一条规则的精确评价结果。Deviation 始终是未加权归一化偏差。</summary>
    internal sealed class RuleEvaluation
    {
        public double Penalty;
        public double Deviation;
        public bool Satisfied;

        // 阈值达标前的原始偏差（-1 表示未设置）。达标判定把 Deviation 归零，
        // 但满足程度展示仍应使用真实偏差，避免“已达标 100%”掩盖实际逆序。
        public double RawDeviation = -1;

        // 仅排序规则使用。-1 表示该规则没有可增量维护的逆序统计。
        public int SortComparable = -1;
        public decimal SortBadWeight;

        public RuleEvaluation Clone()
        {
            return new RuleEvaluation
            {
                Penalty = Penalty,
                Deviation = Deviation,
                RawDeviation = RawDeviation,
                Satisfied = Satisfied,
                SortComparable = SortComparable,
                SortBadWeight = SortBadWeight
            };
        }

        public void Reset()
        {
            Penalty = 0;
            Deviation = 0;
            RawDeviation = -1;
            Satisfied = false;
            SortComparable = -1;
            SortBadWeight = 0;
        }
    }

    /// <summary>规则对学生座位的依赖。无法证明安全时由缓存回退全量。</summary>
    internal sealed class RuleDependency
    {
        public readonly HashSet<string> StudentIds = [];
        public bool AffectedByAnySeatChange;
        public bool IsValid = true;
    }

    /// <summary>自上次评价以来累积的座位变化，保留变化前座位用于排序逆序差。</summary>
    internal sealed class SeatChangeInfo
    {
        public readonly HashSet<string> ChangedStudentIds = [];
        public readonly Dictionary<string, Seat> PreviousSeats = [];
        // 第一次实际变化前的排序结果。候选求值后回滚、但尚未重新求值时，
        // _results 仍是候选结果，不能作为下一次差量的基线。
        public readonly Dictionary<string, RuleEvaluation> PreviousSortResults = [];

        public bool TryGetPreviousSortResult(string ruleId, out RuleEvaluation result)
        {
            result = null;
            return !string.IsNullOrEmpty(ruleId)
                && PreviousSortResults.TryGetValue(ruleId, out result);
        }

        public void Clear()
        {
            ChangedStudentIds.Clear();
            PreviousSeats.Clear();
            PreviousSortResults.Clear();
        }
    }

    /// <summary>
    /// 规则结果、学生座位映射、依赖图和组合父节点缓存。
    /// 本类只维护失效与复用，不持有规则语义，保证规则引擎只有一个精确计算内核。
    /// </summary>
    internal sealed class RuleEvaluationCache
    {
        private readonly Dictionary<string, Seat> _studentSeats = [];
        private readonly Dictionary<Seat, string> _seatStudents = [];
        private readonly Dictionary<Seat, bool> _seatActiveStates = [];
        private readonly Dictionary<string, RuleEvaluation> _results = [];
        private readonly Dictionary<string, RuleDependency> _dependencies = [];
        private readonly Dictionary<string, HashSet<string>> _parents = [];
        private readonly HashSet<string> _dirtyRuleIds = [];
        private readonly HashSet<Seat> _notifyUniqueSeats = [];
        private readonly HashSet<string> _notifyNewOccupants = [];
        private readonly HashSet<string> _notifyChangedIds = [];
        private readonly HashSet<string> _dirtyTraversalVisited = [];
        private readonly Stack<string> _dirtyTraversalStack = [];
        private SeatChangeInfo _pendingChange = new();
        private SeatChangeInfo _takenChange = new();

        private bool _hasSeatState;
        private bool _forceFull = true;
        private bool _graphValid = true;
        private bool _hasInvalidDependency;
        private bool _hasLayoutState;
        private Classroom _layoutClassroom;
        private Seat[,] _layoutSeats;
        private int _layoutRows;
        private int _layoutColumns;
        private bool _layoutHasDeskmates;
        private long _layoutVersion;

        public bool RequiresSeatRebuild => !_hasSeatState;
        public bool RequiresFullEvaluation => _forceFull || !_graphValid || _hasInvalidDependency;

        public Seat GetStudentSeat(string studentId)
        {
            if (string.IsNullOrEmpty(studentId)) return null;
            _studentSeats.TryGetValue(studentId, out Seat seat);
            return seat;
        }

        /// <summary>
        /// 评价前核对布局签名。只有布局语义变化才强制全量；普通座位移动仍走增量失效。
        /// </summary>
        public void EnsureLayoutCurrent(Classroom classroom)
        {
            Seat[,] seats = classroom?.Seats;
            int rows = classroom?.Rows ?? 0;
            int columns = classroom?.Columns ?? 0;
            bool hasDeskmates = classroom?.HasDeskmates ?? false;
            long layoutVersion = classroom?.LayoutVersion ?? 0;
            if (!_hasLayoutState || !_hasSeatState || !ReferenceEquals(_layoutClassroom, classroom)
                || !ReferenceEquals(_layoutSeats, seats) || _layoutRows != rows || _layoutColumns != columns
                || _layoutHasDeskmates != hasDeskmates || _layoutVersion != layoutVersion)
            {
                InvalidateResults();
                _layoutClassroom = classroom;
                _layoutSeats = seats;
                _layoutRows = rows;
                _layoutColumns = columns;
                _layoutHasDeskmates = hasDeskmates;
                _layoutVersion = layoutVersion;
                _hasLayoutState = true;
            }
        }

        public void RebuildSeatState(Classroom classroom)
        {
            _studentSeats.Clear();
            _seatStudents.Clear();
            _seatActiveStates.Clear();
            ResetPendingChanges();
            _hasSeatState = classroom != null;
            _layoutClassroom = classroom;
            _layoutSeats = classroom?.Seats;
            _layoutRows = classroom?.Rows ?? 0;
            _layoutColumns = classroom?.Columns ?? 0;
            _layoutHasDeskmates = classroom?.HasDeskmates ?? false;
            _layoutVersion = classroom?.LayoutVersion ?? 0;
            _hasLayoutState = true;

            if (classroom == null || classroom.Seats == null) return;
            int rows = Math.Min(classroom.Rows, classroom.Seats.GetLength(0));
            int columns = Math.Min(classroom.Columns, classroom.Seats.GetLength(1));
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    Seat seat = classroom.Seats[row, column];
                    if (seat == null) continue;
                    _seatActiveStates[seat] = seat.IsActive;
                    string studentId = seat.Student?.Id;
                    if (string.IsNullOrEmpty(studentId)) continue;
                    _seatStudents[seat] = studentId;
                    _studentSeats[studentId] = seat;
                }
            }
        }

        public void InvalidateResults()
        {
            _results.Clear();
            _dirtyRuleIds.Clear();
            ResetPendingChanges();
            _forceFull = true;
            _hasSeatState = false;
        }

        public void InvalidateGraph()
        {
            _dependencies.Clear();
            _parents.Clear();
            _graphValid = true;
            _hasInvalidDependency = false;
            InvalidateResults();
        }

        public void ConfigureGraph(Dictionary<string, HashSet<string>> parents, bool graphValid)
        {
            _parents.Clear();
            if (parents != null)
                foreach (KeyValuePair<string, HashSet<string>> pair in parents)
                    _parents[pair.Key] = pair.Value;
            _graphValid = graphValid;
            if (!graphValid) _forceFull = true;
        }

        public void SetDependency(string ruleId, RuleDependency dependency)
        {
            if (string.IsNullOrEmpty(ruleId) || dependency == null) return;
            _dependencies[ruleId] = dependency;
            if (!dependency.IsValid)
            {
                _hasInvalidDependency = true;
                _forceFull = true;
            }
        }

        /// <summary>开始一次评价。返回 false 表示本次必须全量重算。</summary>
        public bool BeginEvaluation()
        {
            if (_forceFull || !_graphValid || _hasInvalidDependency)
            {
                _results.Clear();
                _dirtyRuleIds.Clear();
                ResetPendingChanges();
                _forceFull = false;
                return false;
            }
            return true;
        }

        public bool TryGet(string ruleId, out RuleEvaluation result)
        {
            result = null;
            return !string.IsNullOrEmpty(ruleId)
                && !_dirtyRuleIds.Contains(ruleId)
                && _results.TryGetValue(ruleId, out result);
        }

        public void Store(string ruleId, RuleEvaluation result)
        {
            if (string.IsNullOrEmpty(ruleId) || result == null) return;
            _results[ruleId] = result;
            _dirtyRuleIds.Remove(ruleId);
        }

        /// <summary>取该规则可复用的结果对象；旧排序结果已由变化记录克隆保存，可原地覆写。</summary>
        public RuleEvaluation GetResultBuffer(string ruleId)
        {
            if (string.IsNullOrEmpty(ruleId) || !_graphValid || _hasInvalidDependency)
                return new RuleEvaluation();
            if (_results.TryGetValue(ruleId, out RuleEvaluation existing) && existing != null)
            {
                existing.Reset();
                return existing;
            }
            RuleEvaluation created = new();
            _results[ruleId] = created;
            return created;
        }

        public SeatChangeInfo TakePendingChange()
        {
            SeatChangeInfo change = _pendingChange;
            SeatChangeInfo next = _takenChange;
            next.Clear();
            _pendingChange = next;
            _takenChange = change;
            return change;
        }

        private void ResetPendingChanges()
        {
            _pendingChange.Clear();
            _takenChange.Clear();
        }

        /// <summary>
        /// 座位已经变化后调用。缓存以自身保存的上一状态识别原占用者，
        /// 因而交换、移动、三循环和区段旋转都可只传实际变化的座位。
        /// </summary>
        public void NotifySeatChange(Classroom classroom, IReadOnlyList<Seat> changedSeats)
        {
            if (changedSeats == null || changedSeats.Count == 0) return;

            if (!_hasSeatState || _forceFull || !_graphValid || _hasInvalidDependency || classroom == null)
            {
                _hasSeatState = false;
                _forceFull = true;
                return;
            }

            HashSet<Seat> uniqueSeats = _notifyUniqueSeats;
            HashSet<string> newOccupants = _notifyNewOccupants;
            HashSet<string> changedIds = _notifyChangedIds;
            uniqueSeats.Clear();
            newOccupants.Clear();
            changedIds.Clear();
            foreach (Seat seat in changedSeats)
            {
                if (seat == null || !uniqueSeats.Add(seat))
                {
                    _hasSeatState = false;
                    _forceFull = true;
                    return;
                }

                if (seat.Row < 0 || seat.Row >= classroom.Rows
                    || seat.Column < 0 || seat.Column >= classroom.Columns
                    || !ReferenceEquals(classroom.Seats[seat.Row, seat.Column], seat))
                {
                    _hasSeatState = false;
                    _forceFull = true;
                    return;
                }

                string newId = seat.Student?.Id;
                if (!string.IsNullOrEmpty(newId) && !newOccupants.Add(newId))
                {
                    // 同一学生出现在多个变化座位时，旧的学生->座位映射不再唯一。
                    _hasSeatState = false;
                    _forceFull = true;
                    return;
                }
            }

            bool layoutChanged = false;
            foreach (Seat seat in uniqueSeats)
            {
                if (!_seatActiveStates.TryGetValue(seat, out bool oldActive) || oldActive != seat.IsActive)
                    layoutChanged = true;
            }

            foreach (Seat seat in uniqueSeats)
            {
                string oldId = _seatStudents.TryGetValue(seat, out string cachedOld) ? cachedOld : null;
                string newId = seat.Student?.Id;
                if (oldId == newId) continue;

                if (!string.IsNullOrEmpty(oldId)) changedIds.Add(oldId);
                if (!string.IsNullOrEmpty(newId)) changedIds.Add(newId);
            }

            if (changedIds.Count > 0 && _pendingChange.ChangedStudentIds.Count == 0)
            {
                foreach (KeyValuePair<string, RuleEvaluation> pair in _results)
                    if (pair.Value.SortComparable >= 0)
                        _pendingChange.PreviousSortResults[pair.Key] = pair.Value.Clone();
            }

            foreach (string studentId in changedIds)
            {
                if (_pendingChange.ChangedStudentIds.Contains(studentId)) continue;
                _pendingChange.ChangedStudentIds.Add(studentId);
                if (_studentSeats.TryGetValue(studentId, out Seat previous))
                    _pendingChange.PreviousSeats[studentId] = previous;
            }

            // 先删除旧映射，再写入新映射，避免同一学生移动时被自己的新记录覆盖删除。
            foreach (Seat seat in uniqueSeats)
            {
                string oldId = _seatStudents.TryGetValue(seat, out string cachedOld) ? cachedOld : null;
                if (!string.IsNullOrEmpty(oldId)
                    && _studentSeats.TryGetValue(oldId, out Seat mapped) && ReferenceEquals(mapped, seat))
                    _studentSeats.Remove(oldId);
                _seatStudents.Remove(seat);
            }
            foreach (Seat seat in uniqueSeats)
            {
                _seatActiveStates[seat] = seat.IsActive;
                string newId = seat.Student?.Id;
                if (string.IsNullOrEmpty(newId)) continue;
                _seatStudents[seat] = newId;
                _studentSeats[newId] = seat;
            }

            if (layoutChanged)
            {
                _forceFull = true;
                _hasSeatState = false;
                return;
            }
            if (changedIds.Count == 0) return;
            foreach (KeyValuePair<string, RuleDependency> pair in _dependencies)
            {
                if (!pair.Value.IsValid)
                {
                    _forceFull = true;
                    _hasSeatState = false;
                    return;
                }

                bool affected = pair.Value.AffectedByAnySeatChange || pair.Value.StudentIds.Overlaps(changedIds);
                if (affected) MarkDirtyWithParents(pair.Key);
            }
        }

        private void MarkDirtyWithParents(string ruleId)
        {
            HashSet<string> visited = _dirtyTraversalVisited;
            Stack<string> stack = _dirtyTraversalStack;
            visited.Clear();
            stack.Clear();
            stack.Push(ruleId);
            while (stack.Count > 0)
            {
                string current = stack.Pop();
                if (!visited.Add(current)) continue;
                _dirtyRuleIds.Add(current);
                if (_parents.TryGetValue(current, out HashSet<string> parents))
                    foreach (string parent in parents) stack.Push(parent);
            }
        }
    }
}
