using System.Collections.Generic;
using System.Linq;
using CodeAstrogator.Core.EditReview;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    public class EditReviewTests
    {
        // ── LineDiff ────────────────────────────────────────────────────────────

        [Fact]
        public void LineDiff_SingleContiguousChange_IsOneHunk()
        {
            var segs = LineDiff.Compute("a\nb\nc", "a\nB\nc");
            var changed = segs.Where(s => s.Kind == SegmentKind.Changed).ToList();
            Assert.Single(changed);
            Assert.Equal(new[] { "b" }, changed[0].OldLines);
            Assert.Equal(new[] { "B" }, changed[0].NewLines);
        }

        [Fact]
        public void LineDiff_TwoSeparateChanges_AreTwoHunks()
        {
            var segs = LineDiff.Compute("a\nb\nc\nd\ne", "a\nB\nc\nD\ne");
            var changed = segs.Where(s => s.Kind == SegmentKind.Changed).ToList();
            Assert.Equal(2, changed.Count);
            Assert.Equal(new[] { "b" }, changed[0].OldLines);
            Assert.Equal(new[] { "D" }, changed[1].NewLines);
        }

        [Fact]
        public void LineDiff_PureInsertion_HasNoDeletedLines()
        {
            var segs = LineDiff.Compute("a\nc", "a\nb\nc");
            var changed = Assert.Single(segs, s => s.Kind == SegmentKind.Changed);
            Assert.Empty(changed.OldLines);
            Assert.Equal(new[] { "b" }, changed.NewLines);
        }

        [Fact]
        public void LineDiff_PureDeletion_HasNoAddedLines()
        {
            var segs = LineDiff.Compute("a\nb\nc", "a\nc");
            var changed = Assert.Single(segs, s => s.Kind == SegmentKind.Changed);
            Assert.Equal(new[] { "b" }, changed.OldLines);
            Assert.Empty(changed.NewLines);
        }

        [Fact]
        public void LineDiff_CrlfVsLf_TreatedAsEqual()
        {
            var segs = LineDiff.Compute("a\r\nb\r\nc", "a\nb\nc");
            Assert.DoesNotContain(segs, s => s.Kind == SegmentKind.Changed);
        }

        [Fact]
        public void LineDiff_SegmentsPartitionBothTexts()
        {
            const string oldText = "one\ntwo\nthree\nfour\nfive";
            const string newText = "one\nTWO\nthree\nfour\nFIVE!";
            var segs = LineDiff.Compute(oldText, newText);
            var rebuiltOld = string.Join("\n", segs.SelectMany(s => s.OldLines));
            var rebuiltNew = string.Join("\n", segs.SelectMany(s => s.NewLines));
            Assert.Equal(oldText, rebuiltOld);
            Assert.Equal(newText, rebuiltNew);
        }

        [Fact]
        public void LineDiff_NoChange_HasNoHunks()
        {
            var segs = LineDiff.Compute("a\nb", "a\nb");
            Assert.DoesNotContain(segs, s => s.Kind == SegmentKind.Changed);
        }

        /// <summary>Regression: a handful of edits scattered across a file far larger than the LCS cap
        /// used to blow the whole span between the first and last edit into ONE hunk (the real case was a
        /// 6.5k-line JSON language file reporting "+5108 -5108" for ~60 changed lines, which then made
        /// the editor unscrollable). The unique-line anchoring must keep the hunks tight.</summary>
        [Fact]
        public void LineDiff_ScatteredEditsInHugeFile_StayGranular()
        {
            // 6565 lines, matching the file that triggered the bug. Every line is distinct, as in a JSON
            // language file where each line carries its own key.
            const int lineCount = 6565;
            var oldLines = new string[lineCount];
            for (int i = 0; i < lineCount; i++)
                oldLines[i] = "\"Node" + i + "\" : \"value " + i + "\",";

            // 20 edits spread from line 1126 to line 6200 → a differing middle of ~5000 lines, well over
            // the LCS cap, but only 20 lines actually differ.
            var newLines = (string[])oldLines.Clone();
            var editedIndices = new List<int>();
            for (int i = 1126; i <= 6200; i += 267)
            {
                newLines[i] = "\"Node" + i + "\" : \"EDITED " + i + "\",";
                editedIndices.Add(i);
            }

            var segs = LineDiff.Compute(string.Join("\n", oldLines), string.Join("\n", newLines));
            var changed = segs.Where(s => s.Kind == SegmentKind.Changed).ToList();

            // One hunk per edited line, each exactly one line wide — not one giant hunk.
            Assert.Equal(editedIndices.Count, changed.Count);
            Assert.All(changed, c =>
            {
                Assert.Single(c.OldLines);
                Assert.Single(c.NewLines);
            });
            // The counts the review UI reports must match the real edit, not the file size.
            Assert.Equal(editedIndices.Count, changed.Sum(c => c.NewLines.Count));
            Assert.Equal(editedIndices.Count, changed.Sum(c => c.OldLines.Count));
        }

        /// <summary>The partition invariant (concatenating the segments reproduces both inputs verbatim)
        /// is what lets accept/reject reconstruct the file byte-for-byte — it must survive the
        /// over-cap anchoring path too, not just the plain LCS path.</summary>
        [Fact]
        public void LineDiff_HugeFile_SegmentsStillPartitionBothTexts()
        {
            var oldLines = new string[5000];
            var newLines = new string[5200];
            for (int i = 0; i < 5000; i++) oldLines[i] = "line " + i;
            for (int i = 0; i < 5200; i++) newLines[i] = "line " + i;   // 200 appended
            newLines[10] = "changed near the top";
            newLines[2500] = "changed in the middle";
            newLines[4990] = "changed near the end";

            var oldText = string.Join("\n", oldLines);
            var newText = string.Join("\n", newLines);
            var segs = LineDiff.Compute(oldText, newText);

            Assert.Equal(oldText, string.Join("\n", segs.SelectMany(s => s.OldLines)));
            Assert.Equal(newText, string.Join("\n", segs.SelectMany(s => s.NewLines)));
        }

        /// <summary>A large region with no line unique to both sides has no anchors to split on; the
        /// fallback single hunk must still be produced (correct, just not granular) rather than looping
        /// or throwing.</summary>
        [Fact]
        public void LineDiff_HugeFileWithNoUniqueLines_FallsBackToOneHunk()
        {
            var oldText = string.Join("\n", Enumerable.Repeat("same", 4000));
            var newText = string.Join("\n", Enumerable.Repeat("other", 4000));
            var segs = LineDiff.Compute(oldText, newText);

            var changed = Assert.Single(segs, s => s.Kind == SegmentKind.Changed);
            Assert.Equal(4000, changed.OldLines.Count);
            Assert.Equal(4000, changed.NewLines.Count);
            Assert.Equal(oldText, string.Join("\n", segs.SelectMany(s => s.OldLines)));
            Assert.Equal(newText, string.Join("\n", segs.SelectMany(s => s.NewLines)));
        }

        /// <summary>Anchoring keys on the \r-trimmed line, so mismatched line endings must not read as
        /// "every line changed" on the over-cap path either. Two edits far apart force the differing
        /// middle over the cap so the anchoring path is the one under test.</summary>
        [Fact]
        public void LineDiff_HugeFile_CrlfVsLf_OnlyRealEditsAreHunks()
        {
            var oldLines = new string[4000];
            for (int i = 0; i < 4000; i++) oldLines[i] = "line " + i;
            var newLines = (string[])oldLines.Clone();
            newLines[10] = "edited near the top";
            newLines[3990] = "edited near the end";

            // Old side CRLF, new side LF → every line differs byte-wise, only two differ logically.
            var segs = LineDiff.Compute(string.Join("\r\n", oldLines), string.Join("\n", newLines));
            var changed = segs.Where(s => s.Kind == SegmentKind.Changed).ToList();

            Assert.Equal(2, changed.Count);
            Assert.Equal(new[] { "edited near the top" }, changed[0].NewLines);
            Assert.Equal(new[] { "edited near the end" }, changed[1].NewLines);
        }

        // ── FindStartLine ─────────────────────────────────────────────────────────

        [Fact]
        public void FindStartLine_ReturnsOneBasedLineOfFirstOccurrence()
        {
            Assert.Equal(2, EditReviewSession.FindStartLine("x\nold\nz", "old"));
            Assert.Equal(1, EditReviewSession.FindStartLine("old\nz", "old"));
        }

        [Fact]
        public void FindStartLine_MissingOrEmpty_ReturnsOne()
        {
            Assert.Equal(1, EditReviewSession.FindStartLine("x\ny", "absent"));
            Assert.Equal(1, EditReviewSession.FindStartLine("", "x"));
            Assert.Equal(1, EditReviewSession.FindStartLine("x\ny", ""));
        }

        [Fact]
        public void FindStartLine_NormalisesCrlfBeforeSearch()
        {
            Assert.Equal(2, EditReviewSession.FindStartLine("x\r\nold\r\nz", "old"));
        }

        // ── EditReviewSession: build ──────────────────────────────────────────────

        [Fact]
        public void Build_Edit_AnchorsHunkToRealFileLine()
        {
            var input = new JObject { ["file_path"] = "f.cs", ["old_string"] = "old", ["new_string"] = "new" };
            var review = EditReviewSession.Build("Edit", input, () => "x\nold\nz");
            var hunk = Assert.Single(review.Hunks);
            Assert.Equal(2, hunk.AnchorLine);            // "old" sits on line 2
            Assert.Equal(0, hunk.Index);
            Assert.Equal(HunkState.Pending, hunk.State);
        }

        [Fact]
        public void Build_NoOpEdit_HasNoHunks()
        {
            var input = new JObject { ["file_path"] = "f.cs", ["old_string"] = "same", ["new_string"] = "same" };
            var review = EditReviewSession.Build("Edit", input, () => "same");
            Assert.False(review.HasHunks);
            Assert.Null(review.BuildUpdatedInput());
        }

        // ── EditReviewSession: reconstruction ─────────────────────────────────────

        [Fact]
        public void Reconstruct_Edit_AllAccepted_EchoesOriginalNewStringExactly()
        {
            var input = new JObject { ["file_path"] = "f.cs", ["old_string"] = "a\nb\nc", ["new_string"] = "a\nB\nc" };
            var review = EditReviewSession.Build("Edit", input, () => "a\nb\nc");
            review.AcceptPending();
            var updated = review.BuildUpdatedInput();
            Assert.NotNull(updated);
            Assert.Equal("a\nB\nc", updated!.Value<string>("new_string"));
            Assert.Equal("f.cs", updated.Value<string>("file_path")); // siblings preserved
        }

        [Fact]
        public void Reconstruct_Edit_AllRejected_ReturnsNull()
        {
            var input = new JObject { ["file_path"] = "f.cs", ["old_string"] = "a\nb", ["new_string"] = "a\nB" };
            var review = EditReviewSession.Build("Edit", input, () => "a\nb");
            foreach (var h in review.Hunks) h.State = HunkState.Rejected;
            Assert.Null(review.BuildUpdatedInput());
        }

        [Fact]
        public void Reconstruct_Edit_PartialAccept_MergesOnlyAcceptedHunks()
        {
            var input = new JObject { ["file_path"] = "f.cs", ["old_string"] = "a\nb\nc\nd\ne", ["new_string"] = "a\nB\nc\nD\ne" };
            var review = EditReviewSession.Build("Edit", input, () => "a\nb\nc\nd\ne");
            Assert.Equal(2, review.Hunks.Count);
            review.Hunks[0].State = HunkState.Accepted; // b -> B
            review.Hunks[1].State = HunkState.Rejected; // keep d
            var updated = review.BuildUpdatedInput();
            Assert.Equal("a\nB\nc\nd\ne", updated!.Value<string>("new_string"));
        }

        [Fact]
        public void Reconstruct_Write_PartialAccept_RebuildsFullFileContent()
        {
            var input = new JObject { ["file_path"] = "f.cs", ["content"] = "a\nB\nc\nD\ne" };
            var review = EditReviewSession.Build("Write", input, () => "a\nb\nc\nd\ne");
            Assert.Equal(2, review.Hunks.Count);
            review.Hunks[0].State = HunkState.Rejected; // keep b
            review.Hunks[1].State = HunkState.Accepted; // d -> D
            var updated = review.BuildUpdatedInput();
            Assert.Equal("a\nb\nc\nD\ne", updated!.Value<string>("content"));
        }

        [Fact]
        public void Reconstruct_MultiEdit_DropsFullyRejectedEdits()
        {
            var input = new JObject
            {
                ["file_path"] = "f.cs",
                ["edits"] = new JArray
                {
                    new JObject { ["old_string"] = "a", ["new_string"] = "A" },
                    new JObject { ["old_string"] = "b", ["new_string"] = "B" },
                },
            };
            var review = EditReviewSession.Build("MultiEdit", input, () => "a\nb");
            Assert.Equal(2, review.Hunks.Count);
            review.Hunks[0].State = HunkState.Accepted; // edit 0 kept
            review.Hunks[1].State = HunkState.Rejected; // edit 1 dropped
            var updated = review.BuildUpdatedInput();
            var edits = (JArray)updated!["edits"]!;
            Assert.Single(edits);
            Assert.Equal("a", edits[0].Value<string>("old_string"));
            Assert.Equal("A", edits[0].Value<string>("new_string"));
        }

        [Fact]
        public void Reconstruct_MultiEdit_KeepsAcceptedAndDoesNotDropLineEndingOnlyEdits()
        {
            var input = new JObject
            {
                ["file_path"] = "f.cs",
                ["edits"] = new JArray
                {
                    new JObject { ["old_string"] = "a", ["new_string"] = "A" },
                    new JObject { ["old_string"] = "p\r\nq", ["new_string"] = "p\nq" }, // only line endings → zero hunks
                },
            };
            var review = EditReviewSession.Build("MultiEdit", input, () => "a\np\r\nq");
            Assert.Single(review.Hunks); // only a->A yields a reviewable hunk
            review.AcceptPending();
            var edits = (JArray)review.BuildUpdatedInput()!["edits"]!;
            Assert.Equal(2, edits.Count); // the line-ending-only edit must survive, not be silently dropped
            Assert.Equal("p\r\nq", edits[1].Value<string>("old_string"));
            Assert.Equal("p\nq", edits[1].Value<string>("new_string"));
        }

        [Fact]
        public void Reconstruct_MultiEdit_AllRejected_ReturnsNull()
        {
            var input = new JObject
            {
                ["file_path"] = "f.cs",
                ["edits"] = new JArray { new JObject { ["old_string"] = "a", ["new_string"] = "A" } },
            };
            var review = EditReviewSession.Build("MultiEdit", input, () => "a");
            review.Hunks[0].State = HunkState.Rejected;
            Assert.Null(review.BuildUpdatedInput());
        }

        [Fact]
        public void Reconstruct_MultiEdit_PreservesReplaceAllFlagOnKeptEdits()
        {
            var input = new JObject
            {
                ["file_path"] = "f.cs",
                ["edits"] = new JArray { new JObject { ["old_string"] = "a", ["new_string"] = "A", ["replace_all"] = true } },
            };
            var review = EditReviewSession.Build("MultiEdit", input, () => "a");
            review.AcceptPending();
            var edits = (JArray)review.BuildUpdatedInput()!["edits"]!;
            Assert.True(edits[0].Value<bool>("replace_all"));
        }

        // ── Post-turn "Review edits at end of turn": whole-file Write model ────────
        // The feature models each changed file as a Write whose old-text is the pre-turn baseline and
        // whose content is the current on-disk state; BuildUpdatedInput reconstructs the file to write
        // back (accept → current line, reject → baseline line).

        [Fact]
        public void TurnReview_Write_AllAccepted_ContentEqualsCurrentDisk()
        {
            const string baseline = "a\nb\nc";
            const string current = "a\nB\nc\nd"; // Claude changed b→B and appended d
            var review = EditReviewSession.Build("Write", new JObject { ["file_path"] = "f.cs", ["content"] = current }, () => baseline);
            review.AcceptPending();
            Assert.Equal(current, review.BuildUpdatedInput()!.Value<string>("content"));
        }

        [Fact]
        public void TurnReview_Write_AllRejected_ReturnsNull_SoBridgeRevertsToBaseline()
        {
            var review = EditReviewSession.Build("Write", new JObject { ["file_path"] = "f.cs", ["content"] = "a\nB\nc" }, () => "a\nb\nc");
            foreach (var h in review.Hunks) h.State = HunkState.Rejected;
            // null ⇒ the host writes the baseline back (full revert of the turn's changes to this file)
            Assert.Null(review.BuildUpdatedInput());
        }

        [Fact]
        public void TurnReview_Write_NewFile_BaselineEmpty_AcceptKeepsContent_RejectAllReturnsNull()
        {
            // baseline "" models a file created during the turn (host marks it isNew).
            var accepted = EditReviewSession.Build("Write", new JObject { ["file_path"] = "n.cs", ["content"] = "line1\nline2" }, () => "");
            Assert.True(accepted.HasHunks);
            accepted.AcceptPending();
            Assert.Equal("line1\nline2", accepted.BuildUpdatedInput()!.Value<string>("content"));

            var rejected = EditReviewSession.Build("Write", new JObject { ["file_path"] = "n.cs", ["content"] = "line1\nline2" }, () => "");
            foreach (var h in rejected.Hunks) h.State = HunkState.Rejected;
            // null + isNew ⇒ the host deletes the created file rather than leaving it emptied.
            Assert.Null(rejected.BuildUpdatedInput());
        }

        [Theory]
        [InlineData("a\nb\nc", "a", true)]          // the last lines of a file without a final line break
        [InlineData("a\nb\nc\n", "a\n", false)]     // the empty line after the final break is still there
        [InlineData("a\nb\nc", "a\nc", false)]
        [InlineData("a\nb", "a\nX", false)]
        public void TurnReview_DeletionAtTheEnd_IsRecognised(string oldText, string newText, bool pastEnd)
        {
            var input = new JObject { ["file_path"] = "x.cs", ["content"] = newText };
            var hunk = Assert.Single(EditReviewSession.Build("Write", input, () => oldText).Hunks);
            Assert.Equal(pastEnd, hunk.IsPastEnd(newText.Split('\n').Length));
        }

        [Fact]
        public void TurnReview_Write_AppliedAnchor_UsesNewFileCoordinates()
        {
            // baseline "a\nb\nc" → current "X\nY\na\nB\nc": prepend X,Y and change b→B.
            // Old-coord anchors differ from new-coord anchors once lines are inserted above.
            var review = EditReviewSession.Build("Write",
                new JObject { ["file_path"] = "f.cs", ["content"] = "X\nY\na\nB\nc" }, () => "a\nb\nc");
            Assert.Equal(2, review.Hunks.Count);

            // hunk 0 = the leading insertion (X,Y): both anchors at line 1
            Assert.Empty(review.Hunks[0].DeletedLines);
            Assert.Equal(new[] { "X", "Y" }, review.Hunks[0].AddedLines);
            Assert.Equal(1, review.Hunks[0].AnchorLine);
            Assert.Equal(1, review.Hunks[0].AppliedAnchorLine);

            // hunk 1 = b→B: old-text line 2, but NEW-text line 4 (after X,Y,a). Applied mode anchors here.
            Assert.Equal(2, review.Hunks[1].AnchorLine);
            Assert.Equal(4, review.Hunks[1].AppliedAnchorLine);
        }

        [Fact]
        public void TurnReview_Write_PreservesCrlfByteExact()
        {
            const string baseline = "a\r\nb\r\nc\r\n";
            const string current = "a\r\nB\r\nc\r\n"; // same CRLF line endings, only b→B
            var review = EditReviewSession.Build("Write", new JObject { ["file_path"] = "f.cs", ["content"] = current }, () => baseline);
            review.AcceptPending();
            Assert.Equal(current, review.BuildUpdatedInput()!.Value<string>("content")); // byte-for-byte, CRLF intact
        }

        // A file without a final line break: the line above an undone change at the end is the last one in only one of
        // the two texts, so its break must come from the original (else a lone \n in a CRLF file, or a stray \r at the end).
        [Theory]
        [InlineData("a\r\nb\r\nc\r\nd", "a\r\nB\r\nc", "a\r\nB\r\nc\r\nd")]        // undo the deleted last line
        [InlineData("a\r\nb\r\nc", "a\r\nB\r\nc\r\nd\r\ne", "a\r\nB\r\nc")]         // undo appended lines
        [InlineData("a\r\nb\r\nc", "a\r\nB\r\nc\r\n", "a\r\nB\r\nc")]               // undo an added final break
        [InlineData("a\r\nb\r\nc\r\n", "a\r\nB\r\nc", "a\r\nB\r\nc\r\n")]           // undo a removed final break
        [InlineData("a\nb\nc\nd", "a\nB\nc", "a\nB\nc\nd")]
        public void TurnReview_KeepFirst_UndoLastChange_KeepsTheLineBreaks(string baseline, string current, string expected)
        {
            var review = EditReviewSession.Build("Write", new JObject { ["file_path"] = "f.txt", ["content"] = current }, () => baseline);
            Assert.Equal(2, review.Hunks.Count);
            review.Hunks[0].State = HunkState.Accepted;
            review.Hunks[1].State = HunkState.Rejected;
            Assert.Equal(expected, review.BuildUpdatedInput()!.Value<string>("content"));

            // and the other way round: the kept change at the end is exactly what Claude wrote
            review.Hunks[0].State = HunkState.Rejected;
            review.Hunks[1].State = HunkState.Accepted;
            Assert.Equal(current.Replace("B", "b"), review.BuildUpdatedInput()!.Value<string>("content"));
        }

        [Fact]
        public void IsReviewableTool_OnlyEditWriteMultiEdit()
        {
            Assert.True(EditReviewSession.IsReviewableTool("Edit"));
            Assert.True(EditReviewSession.IsReviewableTool("Write"));
            Assert.True(EditReviewSession.IsReviewableTool("MultiEdit"));
            Assert.False(EditReviewSession.IsReviewableTool("Bash"));
            Assert.False(EditReviewSession.IsReviewableTool("NotebookEdit"));
        }
    }
}
