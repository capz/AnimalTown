#!/usr/bin/env python3
"""Exercise the exact embedded Run Command implementation without a VM or credentials."""
import datetime
import hashlib
import io
from pathlib import Path
import shutil
import stat
import subprocess
import tempfile
import types
import unittest
from unittest.mock import patch
import zipfile

SOURCE = Path(__file__).resolve().parents[1] / 'tools/deploy-azure-vm.sh'
BODY = SOURCE.read_text().split("<<'ANIMALTOWN_DEPLOY_PY'\n", 1)[1].rsplit('\nANIMALTOWN_DEPLOY_PY', 1)[0]
deployment = types.ModuleType('azure_vm_deployment')
exec(compile(BODY, str(SOURCE), 'exec'), deployment.__dict__)
COMMIT = 'b' * 40
PREVIOUS = 'a' * 40
VERSION = '0.42.0'
URL = f'https://github.com/capz/AnimalTown/releases/download/v{VERSION}/AnimalTown-server-{VERSION}.zip'


def bundle(path, extra=None, identity=None):
    files = {
        'AnimalTown.Server.dll': b'compiled release fixture',
        'AnimalTown.Server.runtimeconfig.json': b'{}',
        'Schema.sql': b'CREATE TABLE IF NOT EXISTS fixture(id int);',
        'online-poc.ps1': b'# existing runtime launcher fixture',
        'online.compose.yml': b'name: animaltown-online-poc\nservices: {}\n',
        'BUILD.txt': (identity or f'Version: {VERSION}\nServer source: {COMMIT}\nDirty: False\n').encode(),
    }
    with zipfile.ZipFile(path, 'w') as archive:
        for name, value in files.items():
            archive.writestr(name, value)
        if extra:
            archive.writestr(*extra)
    return hashlib.sha256(path.read_bytes()).hexdigest()


class DeploymentTests(unittest.TestCase):
    def test_run_command_wrapper_works_with_posix_shell(self):
        result = subprocess.run(['/bin/sh', str(SOURCE)], capture_output=True, text=True)
        self.assertEqual(result.returncode, 1)
        self.assertIn('Expected ASSET_URL SHA256 SOURCE_SHA VERSION.', result.stderr)

    def test_amsterdam_window_in_winter_and_summer(self):
        for month, start, end in ((1, 20, 1), (7, 19, 0)):
            for hour, minute, allowed in ((start - 1, 59, False), (start, 0, True), (23, 59, True), (end, 0, False)):
                with self.subTest(month=month, hour=hour, minute=minute):
                    moment = datetime.datetime(2026, month, 10, hour, minute, tzinfo=datetime.timezone.utc)
                    if allowed:
                        deployment.require_window(moment)
                    else:
                        with self.assertRaises(deployment.DeploymentError):
                            deployment.require_window(moment)

    def test_request_rejects_non_release_inputs(self):
        good = [URL, 'c' * 64, COMMIT, VERSION]
        self.assertEqual(deployment.request(good), tuple(good))
        for index, value in ((0, URL.replace('github.com/', 'github.com.attacker/')), (0, URL + '?redirect=elsewhere'), (1, 'c' * 63), (2, 'b' * 39), (3, '0.42.0+branch')):
            bad = good.copy()
            bad[index] = value
            with self.subTest(index=index, value=value), self.assertRaises(deployment.DeploymentError):
                deployment.request(bad)

    def test_zip_digest_identity_and_unsafe_paths(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            archive = root / 'server.zip'
            digest = bundle(archive)
            deployment.unpack(archive, root / 'valid', digest, COMMIT, VERSION)
            self.assertTrue((root / 'valid/AnimalTown.Server.dll').is_file())
            with self.assertRaises(deployment.DeploymentError):
                deployment.unpack(archive, root / 'wrong-digest', '0' * 64, COMMIT, VERSION)
            for index, name in enumerate(('../escape', '/absolute', 'folder\\escape', 'C:escape')):
                digest = bundle(archive, (name, b'bad'))
                with self.subTest(name=name), self.assertRaises(deployment.DeploymentError):
                    deployment.unpack(archive, root / f'unsafe-{index}', digest, COMMIT, VERSION)
            link = zipfile.ZipInfo('link')
            link.create_system = 3
            link.external_attr = (stat.S_IFLNK | 0o777) << 16
            digest = bundle(archive, (link, b'/etc/passwd'))
            with self.assertRaises(deployment.DeploymentError):
                deployment.unpack(archive, root / 'symlink', digest, COMMIT, VERSION)
            digest = bundle(archive, identity=f'Version: {VERSION}\nServer source: {PREVIOUS}\nDirty: False\n')
            with self.assertRaises(deployment.DeploymentError):
                deployment.unpack(archive, root / 'wrong-source', digest, COMMIT, VERSION)

    def exercise_update(self, candidate_failure=False, close_window=False, stop_failure=False, retry=False, close_after_backup=False, close_after_stop=False):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            install = root / 'animaltown'
            releases = install / 'releases'
            old = releases / PREVIOUS
            old.mkdir(parents=True)
            (old / 'online-poc.ps1').write_text('# old launcher')
            (install / 'current').symlink_to(old)
            data = releases / 'AnimalTown-online-data'
            data.mkdir()
            settings = 'ONLINE_POC_PASSWORD=preserved-private-fixture\nONLINE_POC_PORT=5199\n'
            (data / 'private.env').write_text(settings)
            (data / 'town-record').write_bytes(b'persistent town')
            token = root / 'token'
            token.write_text('private-connector-fixture')
            archive = root / 'server.zip'
            digest = bundle(archive)
            actions = []

            def launch(release, action):
                actions.append((release.name, action))
                if stop_failure and release == old and action == 'Stop':
                    raise deployment.DeploymentError('old stop fixture')
                if action == 'Backup':
                    (data / 'town-backup.dump').write_bytes(b'backup fixture')
                self.assertEqual((data / 'town-record').read_bytes(), b'persistent town')

            health = [deployment.DeploymentError('candidate failed'), None] if candidate_failure else []
            health += [None] * 3
            window_calls = 0

            def window():
                nonlocal window_calls
                window_calls += 1
                closed = (close_window and window_calls == 2) or (close_after_backup and window_calls == 4) or (close_after_stop and window_calls == 5)
                if closed:
                    raise deployment.WindowClosed('window ended')

            with patch.multiple(deployment, ROOT=install, TOKEN=token, LOCK=root / 'lock'), \
                    patch.object(deployment.os, 'geteuid', return_value=0), \
                    patch.object(deployment.shutil, 'which', return_value='/installed/tool'), \
                    patch.object(deployment, 'run', return_value=''), \
                    patch.object(deployment, 'require_window', side_effect=window), \
                    patch.object(deployment, 'download', side_effect=lambda url, destination: shutil.copyfile(archive, destination)), \
                    patch.object(deployment, 'launcher', side_effect=launch), \
                    patch.object(deployment, 'healthy', side_effect=health), \
                    patch('sys.stdout', new=io.StringIO()), patch('sys.stderr', new=io.StringIO()):
                if candidate_failure or close_window or stop_failure or close_after_backup or close_after_stop:
                    with self.assertRaises(deployment.DeploymentError):
                        deployment.deploy([URL, digest, COMMIT, VERSION])
                    self.assertEqual((install / 'current').resolve(), old)
                else:
                    deployment.deploy([URL, digest, COMMIT, VERSION])
                if retry:
                    # The verified candidate remains cached; retry must reuse it without deleting files
                    # which a failed application/container could still have mounted.
                    with patch.object(deployment, 'download', side_effect=AssertionError('verified candidate should be reused')):
                        deployment.deploy([URL, digest, COMMIT, VERSION])
            expected_current = old if (candidate_failure or close_window or stop_failure or close_after_backup or close_after_stop) and not retry else releases / COMMIT
            self.assertEqual((install / 'current').resolve(), expected_current)
            self.assertEqual((data / 'private.env').read_text(), settings)
            self.assertEqual((data / 'town-record').read_bytes(), b'persistent town')
            if close_window:
                self.assertEqual(actions, [])
                self.assertFalse((releases / COMMIT).exists())
            else:
                if close_after_backup:
                    self.assertEqual(actions[:2], [(PREVIOUS, 'Backup'), (PREVIOUS, 'Backup')])
                else:
                    self.assertEqual(actions[:2], [(PREVIOUS, 'Backup'), (PREVIOUS, 'Stop')])
                self.assertTrue((data / 'town-backup.dump').exists())
                self.assertEqual(stat.S_IMODE((data / 'cloudflare-tunnel.token').stat().st_mode), 0o600)
                if (candidate_failure or stop_failure or close_after_stop) and not retry:
                    self.assertEqual(actions[-2:], [(COMMIT, 'Stop'), (PREVIOUS, 'Start')])
                else:
                    self.assertEqual(actions[-1], (COMMIT, 'Start'))
                if close_after_stop:
                    self.assertNotIn((COMMIT, 'Start'), actions)

    def test_update_preserves_data_and_switches_only_after_health(self):
        self.exercise_update()

    def test_failed_candidate_restarts_previous_app_without_database_restore(self):
        self.exercise_update(candidate_failure=True)

    def test_partially_failed_old_stop_attempts_application_recovery(self):
        self.exercise_update(stop_failure=True)

    def test_download_crossing_window_performs_no_stack_mutations(self):
        self.exercise_update(close_window=True)

    def test_failed_release_can_be_retried_without_deleting_cached_application(self):
        self.exercise_update(candidate_failure=True, retry=True)

    def test_window_closing_after_candidate_install_allows_later_retry(self):
        self.exercise_update(close_after_backup=True, retry=True)

    def test_window_closing_during_stop_recovers_old_application_only(self):
        self.exercise_update(close_after_stop=True)

    def exercise_first_rollout(self, preexisting=False):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            install = root / 'animaltown'
            data = install / 'releases/AnimalTown-online-data'
            token = root / 'token'
            token.write_text('private-connector-fixture')
            archive = root / 'server.zip'
            digest = bundle(archive)
            project_exists = preexisting
            commands = []
            actions = []

            def command(label, arguments, **options):
                nonlocal project_exists
                commands.append(arguments)
                if label == 'Existing stack check':
                    return 'project-container-fixture' if project_exists else ''
                if label == 'Failed first rollout cleanup':
                    self.assertTrue(project_exists)
                    self.assertIn('down', arguments)
                    self.assertNotIn('--volumes', arguments)
                    self.assertNotIn('-v', arguments)
                    self.assertNotIn('--remove-orphans', arguments)
                    self.assertEqual((data / 'town-record').read_bytes(), b'first rollout town')
                    project_exists = False
                return ''

            def launch(release, action):
                nonlocal project_exists
                actions.append(action)
                if action == 'Start':
                    project_exists = True
                    if not (data / 'private.env').exists():
                        (data / 'private.env').write_text('ONLINE_POC_PASSWORD=preserved-fixture\n')
                        (data / 'town-record').write_bytes(b'first rollout town')

            with patch.multiple(deployment, ROOT=install, TOKEN=token, LOCK=root / 'lock'), \
                    patch.object(deployment.os, 'geteuid', return_value=0), \
                    patch.object(deployment.shutil, 'which', return_value='/installed/tool'), \
                    patch.object(deployment, 'run', side_effect=command), \
                    patch.object(deployment, 'require_window'), \
                    patch.object(deployment, 'download', side_effect=lambda url, destination: shutil.copyfile(archive, destination)) as download, \
                    patch.object(deployment, 'launcher', side_effect=launch), \
                    patch.object(deployment, 'healthy', side_effect=[deployment.DeploymentError('first rollout failed health'), None]), \
                    patch('sys.stdout', new=io.StringIO()), patch('sys.stderr', new=io.StringIO()):
                with self.assertRaises(deployment.DeploymentError):
                    deployment.deploy([URL, digest, COMMIT, VERSION])
                self.assertFalse((install / 'current').exists())
                if preexisting:
                    self.assertTrue(project_exists)
                    self.assertEqual(actions, [])
                    download.assert_not_called()
                    self.assertFalse(any('down' in arguments for arguments in commands))
                else:
                    self.assertFalse(project_exists)
                    self.assertEqual(actions, ['Start', 'Stop'])
                    deployment.deploy([URL, digest, COMMIT, VERSION])
                    self.assertTrue(project_exists)
                    self.assertEqual(actions, ['Start', 'Stop', 'Start'])
                    self.assertEqual((install / 'current').resolve(), install / 'releases' / COMMIT)
                    self.assertEqual((data / 'town-record').read_bytes(), b'first rollout town')
                    self.assertEqual(download.call_count, 1)

    def test_failed_first_deployment_removes_own_containers_and_can_retry(self):
        self.exercise_first_rollout()

    def test_first_deployment_refuses_untracked_stack_without_changing_it(self):
        self.exercise_first_rollout(preexisting=True)

    def test_health_checks_preserved_local_port_and_public_origin(self):
        with tempfile.TemporaryDirectory() as temporary:
            data = Path(temporary)
            (data / 'private.env').write_text('ONLINE_POC_PORT=5199\n')
            with patch.object(deployment, 'health_url', return_value=True) as health:
                deployment.healthy(data)
            self.assertEqual([call.args[0] for call in health.call_args_list], [
                'http://127.0.0.1:5199/health', 'https://animaltown.dolphindotnet.dev/health'])


if __name__ == '__main__':
    unittest.main()
