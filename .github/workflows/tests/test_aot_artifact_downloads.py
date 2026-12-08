import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
import zipfile


SCRIPT = Path(__file__).resolve().parents[1] / "aot-size-analysis" / "scripts" / "download-artifacts.sh"


class AotArtifactDownloadTests(unittest.TestCase):
    def run_download(self, pr_names, base_names):
        bash = r"C:\Program Files\Git\bin\bash.exe" if os.name == "nt" else shutil.which("bash")
        with tempfile.TemporaryDirectory(prefix="aot-artifact-test-") as directory:
            root = Path(directory)
            for build, names in (("pr", pr_names), ("base", base_names)):
                artifacts = []
                for name in names:
                    archive = root / f"{build}-{name}.zip"
                    with zipfile.ZipFile(archive, "w") as content:
                        content.writestr(f"{name}/dotnet-aot.mstat", f"{build}-{name}")
                    artifacts.append({
                        "name": name,
                        "resource": {"downloadUrl": f"{build}-{name}"},
                    })
                (root / f"{build}.json").write_text(json.dumps({"value": artifacts}), encoding="utf-8")

            # Replace only network access. Run the real selection, pairing, and extraction.
            env_script = root / "env.sh"
            env_script.write_text("""
curl() {
  local url="" arg
  while [ "$#" -gt 0 ]; do
    arg="$1"
    shift
    case "$arg" in
      https://*/builds/pr/*) url=pr ;;
      https://*/builds/base/*) url=base ;;
      --url) url="$1"; shift ;;
      --output)
        if [[ "$url" == pr || "$url" == base ]]; then
          cp "$FIXTURES/$url.json" "$1"
        else
          printf '%s\\n' "$url" >> "$FIXTURES/downloads"
          cp "$FIXTURES/$url.zip" "$1"
        fi
        shift
        ;;
    esac
  done
}
""", encoding="utf-8", newline="\n")
            if os.name == "nt":
                # Native Windows jq emits CRLF. Match the Linux workflow's output.
                with env_script.open("a", encoding="utf-8", newline="\n") as script:
                    script.write("jq() { command jq \"$@\" | tr -d '\\r'; }\n")
            self.assertNotIn(b"\r", env_script.read_bytes())
            env = dict(os.environ, BASH_ENV=env_script.as_posix(), FIXTURES=root.as_posix())
            output = root / "output"
            result = subprocess.run(
                [bash, SCRIPT.as_posix(), "--azdo-org", "example", "--azdo-project", "public",
                 "--pr-build-id", "pr", "--base-build-id", "base", "--temp-dir", root.as_posix(),
                 "--output-file", output.as_posix()],
                env=env, text=True, capture_output=True,
            )
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            downloads = root / "downloads"
            return (
                output.read_text(),
                downloads.read_text().splitlines() if downloads.exists() else [],
            )

    def test_latest_attempts_are_numeric_and_independent_per_platform_and_build(self):
        output, downloads = self.run_download(
            ["Windows_x64_AOT_AotSizeAnalysis_Attempt2",
             "Linux_x64_AOT_AotSizeAnalysis_Attempt1",
             "Windows_x64_AOT_AotSizeAnalysis_Attempt10",
             "Windows_x64_AOT_AotSizeAnalysis",
             "Linux_x64_AOT_AotSizeAnalysis_Attempt3",
             "Windows_x64_AOT_AotSizeAnalysis_Attempt9"],
            ["Linux_x64_AOT_AotSizeAnalysis",
             "Windows_x64_AOT_AotSizeAnalysis_Attempt4",
             "Windows_x64_AOT_AotSizeAnalysis_Attempt1"],
        )
        self.assertIn("has_artifacts=true\n", output)
        self.assertIn("platforms=Linux_x64_AOT Windows_x64_AOT ", output)
        self.assertCountEqual(downloads, [
            "pr-Linux_x64_AOT_AotSizeAnalysis_Attempt3",
            "base-Linux_x64_AOT_AotSizeAnalysis",
            "pr-Windows_x64_AOT_AotSizeAnalysis_Attempt10",
            "base-Windows_x64_AOT_AotSizeAnalysis_Attempt4",
        ])

    def test_legacy_and_attempt_names_can_be_paired_in_either_build(self):
        legacy = "Mac_arm64_AOT_AotSizeAnalysis"
        for pr_name, base_name in ((legacy, legacy), (legacy, legacy + "_Attempt2"),
                                   (legacy + "_Attempt2", legacy)):
            with self.subTest(pr=pr_name, base=base_name):
                output, downloads = self.run_download([pr_name], [base_name])
                self.assertIn("has_artifacts=true\n", output)
                self.assertCountEqual(downloads, [f"pr-{pr_name}", f"base-{base_name}"])

    def test_unrelated_artifacts_and_unmatched_platforms_are_not_downloaded(self):
        for pr_names, base_names in (
            (["Windows_x64_AOT_Assets"], ["Windows_x64_AOT_Assets"]),
            (["Windows_x64_AOT_Assets_Attempt2"], ["Windows_x64_AOT_Assets_Attempt2"]),
            (["Windows_x64_AOT_AotSizeAnalysis_Attempt2"],
             ["Linux_x64_AOT_AotSizeAnalysis_Attempt2"]),
        ):
            with self.subTest(pr=pr_names, base=base_names):
                output, downloads = self.run_download(pr_names, base_names)
                self.assertIn("has_artifacts=false\n", output)
                self.assertEqual(downloads, [])


if __name__ == "__main__":
    unittest.main()
