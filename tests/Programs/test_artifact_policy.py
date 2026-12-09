"""Keep CI evidence scoped to the current run without hiding test failures."""
from pathlib import Path
from tempfile import TemporaryDirectory
import os
import subprocess
import unittest

import yaml


REPO = Path(__file__).resolve().parents[2]


def workflow(name):
    return yaml.safe_load((REPO / ".github/workflows" / name).read_text())


def artifact_step(steps):
    return next(step for step in steps if "actions/upload-artifact@" in step.get("uses", ""))


class ArtifactPolicyTests(unittest.TestCase):
    def test_ci_capture_preserves_success_failure_and_incomplete_exit_codes(self):
        steps = workflow("ci.yml")["jobs"]["build-test"]["steps"]
        command = next(step["run"] for step in steps if step.get("name", "").startswith("Style probes"))
        for exit_code in (0, 1, 3):
            with self.subTest(exit_code=exit_code), TemporaryDirectory(prefix="gfq-log-policy-") as temp:
                root = Path(temp)
                (root / "scripts").mkdir()
                (root / "scripts/run-tests.sh").write_text(
                    'printf "current-run fixture output\\n"\nexit "$FIXTURE_EXIT"\n'
                )
                result = subprocess.run(
                    ["bash", "-e", "-c", command], cwd=root,
                    env=os.environ | {"RUNNER_TEMP": str(root), "FIXTURE_EXIT": str(exit_code)},
                    capture_output=True, text=True, timeout=10,
                )
                self.assertEqual(result.returncode, exit_code, result.stdout + result.stderr)
                self.assertEqual((root / "backend-tests.log").read_text(), "current-run fixture output\n")

    def test_regular_ci_uploads_only_the_current_failure_log_for_one_day(self):
        upload = artifact_step(workflow("ci.yml")["jobs"]["build-test"]["steps"])
        self.assertEqual(upload["if"], "failure()")
        self.assertEqual(upload["with"]["path"], "${{ runner.temp }}/backend-tests.log")
        self.assertEqual(int(upload["with"]["retention-days"]), 1)

    def test_mutation_upload_includes_only_the_current_run_and_attempt(self):
        steps = workflow("mutation.yml")["jobs"]["mutation"]["steps"]
        run = next(step for step in steps if step.get("run") == "bash scripts/run-mutation.sh all")
        upload = artifact_step(steps)
        self.assertEqual(upload["if"], "always()")
        self.assertEqual(int(upload["with"]["retention-days"]), 1)
        replacements = {"${{ github.run_id }}": "100", "${{ github.run_attempt }}": "2"}
        label = run["env"]["GFQ_MUTATION_LABEL"]
        pattern = upload["with"]["path"]
        for token, value in replacements.items():
            label = label.replace(token, value)
            pattern = pattern.replace(token, value)
        with TemporaryDirectory(prefix="gfq-report-policy-") as temp:
            root = Path(temp)
            current = root / "evidence/mutation" / (label + "-20261210T000000Z")
            for folder in (current, root / "evidence/mutation/ci-100-1-old", root / "evidence/mutation/local-old"):
                folder.mkdir(parents=True)
                (folder / "report.json").write_text("{}")
            self.assertEqual(list(root.glob(pattern)), [current])

    def test_build_records_expire_without_weakening_publication_or_platforms(self):
        publish = workflow("publish.yml")
        job = publish["jobs"]["push-images"]
        build = next(step for step in job["steps"] if "docker/build-push-action@" in step.get("uses", ""))
        self.assertEqual(int(build["env"]["DOCKER_BUILD_RECORD_RETENTION_DAYS"]), 1)
        self.assertEqual(build["with"]["platforms"], "linux/amd64,linux/arm64")
        self.assertIs(build["with"]["push"], True)
        self.assertEqual(job["needs"], ["ci"])


if __name__ == "__main__":
    unittest.main()
