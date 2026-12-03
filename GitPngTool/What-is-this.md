# GitPngTool — Per-Commit Archive in PNG Images

A WPF application (.NET 10, `net10.0-windows`) that packs **every git commit of a range separately** into a
single compressed payload, stores that payload inside lossless PNG "noise" images, and can replay the archive
back into files **or** into real git commits.

Schema version **2**. Images produced by the previous (v1) build are intentionally rejected.

---

## 1. Pipeline

```
[ Git Repo ]
	 │  git log --first-parent --reverse  +  git diff-tree --raw -z  +  git cat-file --batch
	 ▼
[ Staging folder ]   1.bin, 2.bin, 3.bin, …  +  manifest.json
	 │  ZIP (SmallestSize) → Brotli (SmallestSize)
	 ▼
[ payload.br ]  ──►  [ PNG part(s) with GPNG header ]
								│
								▼   (restore plan)
[ Working tree files ]  or  [ Replayed git commits ]
```

Stages are implemented by:

| Stage | Type |
|---|---|
| Commit range + per-commit diff + blob export | `Services/GitService.cs`, `Services/GitBlobReader.cs` |
| Manifest read/write/validate | `Services/ManifestService.cs` |
| ZIP + Brotli | `Services/CompressionService.cs` |
| PNG envelope | `Services/PngNoiseEncoder.cs` |
| Replay (files or commits) | `Services/RestoreService.cs` |
| UI | `MainWindow.xaml` / `MainWindow.xaml.cs` |

---

## 2. Encode workflow (git → PNG)

1. **Repository + range selection.** The grid lists the latest *N* commits (`git log`). The **selected** commit is
   the *oldest* commit included; the range always ends at `HEAD`.
2. **Base commit.** The base is the **first parent** of the selected commit, so a root commit yields an empty base
   and the whole history is exported.
3. **Range walk.** `git log --first-parent --reverse` produces the replay order. Merges are diffed against their
   **first parent only** (see limitations).
4. **Per-commit diff.** For every commit `git diff-tree --raw -z --root -r -M -C` is parsed:

   | git status | Manifest bucket |
   |---|---|
   | `A`, `C`, `T` | `AddedFiles` |
   | `M` | `UpdatedFiles` |
   | `D` | `DeletedFiles` |
   | `R` | `DeletedFiles` (old path) **+** `AddedFiles` (new path, `OldFilePath` set) |

   Submodule entries (`160000`) are skipped and reported as warnings; symlinks (`120000`) are stored with their
   mode and restored as plain files with a warning.
5. **Blob storage.** Full file contents (never deltas) are streamed with one long-lived
   `git cat-file --batch` process into `<FileId>.bin` files in the staging folder. The folder is **flat** — the
   real paths only live in `manifest.json`.
6. **FileId assignment.** IDs are deduplicated by **blob SHA**, so identical content stored by several commits is
   written once. Files are numbered `1, 2, 3, …`.
7. **Compression.** The staging folder is zipped (`CompressionLevel.SmallestSize`) and the zip is Brotli-compressed.
8. **PNG encoding.** The payload is written to the PNG chosen in the Save dialog; the header is 50 bytes:

   ```
   "GPNG" (4) | version (1) | flags (1) | part index (2 LE) | part count (2 LE)
			  | payload length of this part (8 LE) | SHA-256 of this part (32)
   ```

   Payloads above 16 MB are split into `<name>.partNNofMM.png`; decoding any part resolves its siblings.

---

## 3. Manifest format (`manifest.json`)

```json
{
  "SchemaVersion": 2,
  "ToolVersion": "2.0",
  "CreatedUtc": "2026-02-12T10:00:00+00:00",
  "SourceRepository": "repo",
  "BaseCommit": "…",
  "EndCommit": "…",
  "PathFormat": "posix",
  "Files": {
	"1001": { "Length": 812, "Sha256": "…" },
	"1002": { "Length": 2331, "Sha256": "…" }
  },
  "Commits": [
	{
	  "Index": 0,
	  "CommitHash": "…",
	  "ParentCommitHash": "…",
	  "TreeHash": "…",
	  "CommitMessage": "Update Docs",
	  "CommitBody": "",
	  "AuthorName": "Author",
	  "AuthorEmail": "author@example.com",
	  "AuthorDate": "2026-12-01T09:00:00+03:00",
	  "AddedFiles":   [ { "FilePath": "docs/readme-v2.md", "FileId": 1001, "OldFilePath": null, "Mode": "100644" } ],
	  "DeletedFiles": [ { "FilePath": "docs/readme-v1.md" } ],
	  "UpdatedFiles": [ { "FilePath": "docs/How-to-build.md", "FileId": 1002, "Mode": "100644" } ]
	}
  ]
}
```

* Paths are repo-relative POSIX paths (`/`), not prefixed with the repository folder name.
* `Files` is the blob table; the blob for `FileId` *n* is `n.bin` in the same folder as `manifest.json`.
* `CommitHash` / `ParentCommitHash` / `TreeHash` are source-repository hashes. They are **metadata for
  verification only** — replayed commits get new hashes.
* `Index` is the zero-based replay position; it must be unique and contiguous.

### Does a file updated in N commits appear N times?

**Yes, once per commit — but the ID is content-based, not commit-based.**

* `UpdatedFiles` contains one entry for every commit that touched the path.
* `FileId` identifies the **content** (blob SHA-256 dedupe). N different contents ⇒ N different IDs; if a commit
  restores an earlier version (e.g. `v1 → v2 → v3 → v2`), that last entry **reuses** the ID of the second commit
  instead of storing the bytes twice.

---

## 4. Decode / restore plan

The Decode tab exposes the configurable plan (`Models/RestoreOptions.cs`):

| Option | Meaning |
|---|---|
| `TargetDirectory` | Repository or folder to restore into |
| `Mode` | `WorkingTree` (files only) or `GitCommits` (files **+ one real commit per manifest entry**) |
| `Overwrite` | `Overwrite` / `Skip` / `Fail` (WorkingTree mode; commit replay always overwrites) |
| `ApplyDeletions` | Honour `DeletedFiles` entries |
| `VerifyHashes` | Check every blob's length + SHA-256 before it is used |
| `DryRun` | Validate and report, write nothing |
| `FromIndex` / `ToIndex` | Replay a sub-range of commits (empty `ToIndex` = last) |

`FromIndex`/`ToIndex` are **positions inside the archive**, not git hashes and not counts of commits to
create: `0` is the oldest archived commit and the last valid index is `Commits.Count - 1`. `ToIndex` values
past the end are clamped to the last commit; a `FromIndex` outside the archive or greater than `ToIndex`
fails before anything is written, with a message that states how many commits the archive holds and the
valid index range.

Execution:

1. Read `manifest.json`, validate schema, unique indices, path safety (absolute paths, `..`, reserved device
   names, invalid characters) and that every referenced `FileId` exists.
2. Optionally verify blob hashes; a mismatch throws instead of writing corrupted content.
3. For each commit in range: write added/updated files (from their blobs), delete removed files when enabled.
4. In `GitCommits` mode, `git init` the target when needed, stage the changes and create a commit with
   `--allow-empty --no-verify`, reusing the recorded message, author, committer date and `100755` file modes.
   Git runs with `core.autocrlf=false`, `core.safecrlf=false`, `commit.gpgsign=false` so Windows settings cannot
   alter the archived bytes.
5. Compare the resulting `git write-tree` hash with the recorded `TreeHash`; mismatches are reported in
   `RestoreReport.TreeMismatches` instead of failing the run.
6. Report applied commits, files written/deleted/skipped, warnings and mismatches in the log pane.

---

## 5. Known limitations

* **Commit hashes change.** Replay reproduces trees, messages, authors and dates, but committer identity/timestamps
  differ, so hashes cannot match the source. Tree hashes are compared instead.
* **Merges.** Only the first-parent diff is archived; the second-parent history of a merge is not replayed.
* **Linear replay.** `--first-parent --reverse` implies the archived range is a linear chain, not a full DAG.
* **No v1 compatibility.** Images without the `GPNG` header are rejected with an explanatory error.
* **Deleted files carry no content** — the archive records the path only, so restoring a deleted file's old content
  requires an earlier commit in the same range.
* **Symlinks/submodules** are approximated (see encode step 4).

---

## 6. Tests

`GitPngTool.Tests` (MSTest 4, `net10.0-windows`) creates throwaway local repositories under `%TEMP%` and covers:

* `CommitTransferTests`
  * `MoveCommitsBetweenRepositories_PreservesMessagesAndTrees` — commits authored in repo A, archived to PNG, then
	replayed into repo B; messages, file contents and tree hashes are compared.
  * `SameFileUpdatedInMultipleCommits_UsesDistinctIdsPerContent` — the dedupe rule from section 3.
  * `Restore_WorkingTree_WritesFilesAndAppliesDeletions`, `Restore_DryRun_DoesNotWriteAnything`.
* `PngPayloadTests`
  * Multi-part round trip, missing-header rejection, path traversal rejection, blob hash mismatch rejection,
	manifest JSON round trip.

Run with:

```
dotnet test GitPngTool.Tests\GitPngTool.Tests.csproj
```
