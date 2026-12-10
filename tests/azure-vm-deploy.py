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
from unittest.mock import MagicMock, patch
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

    def exercise_update(self, *, candidate_failure=False, close_after_backup=False, retry=False, first=False,
                        unexpected_backend=False):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            install = root / 'animaltown'
            releases = install / 'releases'
            old = releases / PREVIOUS
            original = install / 'src/build/online.compose.yml'
            original.parent.mkdir(parents=True)
            original.write_text('name: animaltown-online-poc')
            previous = original
            if not first:
                old.mkdir(parents=True)
                previous = old / 'online.compose.yml'
                previous.write_text('name: animaltown-online-poc')
                (install / 'current').symlink_to(old)
            settings = 'ONLINE_POC_PASSWORD=preserved-private-fixture\nONLINE_POC_PORT=5199\n'
            (install / 'stack.env').write_text(settings)
            (install / 'tunnel.token').write_text('private-connector-fixture')
            archive = root / 'server.zip'
            digest = bundle(archive)
            target = releases / COMMIT / 'online.compose.yml'
            running_config = Path('/unexpected/compose.yml') if unexpected_backend else previous
            commands = []
            backups = []

            def command(label, arguments, **options):
                nonlocal running_config
                commands.append((label, arguments))
                if label == 'Backend Compose source check':
                    return str(running_config)
                if label.startswith('Running '):
                    return '123456789abc'
                if label in ('Backend replacement', 'Previous backend replacement'):
                    running_config = Path(arguments[arguments.index('-f') + 1])
                    self.assertIn('--no-deps', arguments)
                    self.assertIn('--no-build', arguments)
                    self.assertEqual(arguments[-1], 'backend')
                    self.assertEqual(backups[-1], '123456789abc')
                return ''

            def health(settings_path, check_public=True):
                self.assertEqual(settings_path, install / 'stack.env')
                if candidate_failure and check_public and not any(label == 'Previous backend replacement' for label, _ in commands):
                    raise deployment.DeploymentError('candidate failed')

            def window():
                if close_after_backup and len(backups) == 1:
                    raise deployment.WindowClosed('window ended')

            with patch.multiple(deployment, ROOT=install, LOCK=root / 'lock'), \
                    patch.object(deployment.os, 'geteuid', return_value=0), \
                    patch.object(deployment, 'run', side_effect=command), \
                    patch.object(deployment, 'require_window', side_effect=window), \
                    patch.object(deployment, 'download', side_effect=lambda url, target: shutil.copyfile(archive, target)) as download, \
                    patch.object(deployment, 'backup_database', side_effect=lambda db, _: backups.append(db)), \
                    patch.object(deployment, 'healthy', side_effect=health), \
                    patch('sys.stdout', new=io.StringIO()), patch('sys.stderr', new=io.StringIO()):
                if candidate_failure or close_after_backup or unexpected_backend:
                    with self.assertRaises(deployment.DeploymentError):
                        deployment.deploy([URL, digest, COMMIT, VERSION])
                    self.assertEqual((install / 'current').is_symlink(), not first)
                    if not first:
                        self.assertEqual((install / 'current').resolve(), old)
                else:
                    deployment.deploy([URL, digest, COMMIT, VERSION])
                if retry:
                    with patch.object(deployment, 'require_window'):
                        deployment.deploy([URL, digest, COMMIT, VERSION])
                self.assertEqual(download.call_count, 0 if unexpected_backend else 1)

            if retry or not (candidate_failure or close_after_backup or unexpected_backend):
                self.assertEqual((install / 'current').resolve(), target.parent)
                self.assertEqual(running_config, target)
            elif not unexpected_backend:
                self.assertEqual(running_config, previous)
            self.assertEqual((install / 'stack.env').read_text(), settings)
            self.assertEqual((install / 'tunnel.token').read_text(), 'private-connector-fixture')
            labels = [label for label, _ in commands]
            self.assertFalse(any('down' in args or 'stop' in args for _, args in commands))
            if unexpected_backend:
                self.assertEqual(backups, [])
                self.assertNotIn('Backend image pull', labels)
            if close_after_backup:
                self.assertNotIn('Backend replacement', labels)
            if candidate_failure:
                self.assertIn('Previous backend replacement', labels)

    def test_update_replaces_only_the_backend_in_the_existing_stack(self):
        self.exercise_update()

    def test_failed_first_deployment_recovers_the_original_source_backend_and_can_retry(self):
        self.exercise_update(first=True, candidate_failure=True, retry=True)

    def test_failed_later_deployment_recovers_the_previous_release(self):
        self.exercise_update(candidate_failure=True)

    def test_window_closing_during_backup_preserves_the_original_application(self):
        self.exercise_update(first=True, close_after_backup=True)

    def test_refuses_to_replace_an_unrecognized_live_backend(self):
        self.exercise_update(first=True, unexpected_backend=True)

    def test_backup_copies_a_private_postgresql_dump(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            settings = root / 'stack.env'
            settings.write_text('ONLINE_POC_DATABASE=animaltown_restore_migration\n')

            def postgres_dump(arguments, stdout, **options):
                self.assertEqual(arguments, ['docker', 'exec', 'beefdeadbeef', 'pg_dump', '-U', 'animaltown',
                                             '-d', 'animaltown_restore_migration', '-Fc'])
                stdout.write(b'PGDMP fixture archive')
                stdout.flush()

            with patch.object(deployment, 'ROOT', root), patch.object(deployment.subprocess, 'run', side_effect=postgres_dump):
                deployment.backup_database('beefdeadbeef', settings)
            backup, = (root / 'backups').glob('*.dump')
            self.assertEqual(backup.read_bytes(), b'PGDMP fixture archive')
            self.assertEqual(stat.S_IMODE(backup.stat().st_mode), 0o600)

    def test_health_checks_preserved_local_port_and_staging_origin(self):
        with tempfile.TemporaryDirectory() as temporary:
            settings = Path(temporary) / 'stack.env'
            settings.write_text('ONLINE_POC_PORT=5199\n')
            with patch.object(deployment, 'health_url', return_value=True) as health:
                deployment.healthy(settings)
                deployment.healthy(settings, check_public=False)
            self.assertEqual([call.args[0] for call in health.call_args_list], [
                'http://127.0.0.1:5199/health', 'https://animaltown-dev.dolphindotnet.dev/health',
                'http://127.0.0.1:5199/health'])

    def test_public_probe_uses_an_explicit_deployment_identity(self):
        url = 'https://animaltown-dev.dolphindotnet.dev/health'
        reply = MagicMock(status=200)
        reply.read.return_value = b'{"service":"AnimalTown.Server","protocol":1}'
        reply.__enter__.return_value = reply
        with patch.object(deployment.urllib.request, 'urlopen', return_value=reply) as request:
            self.assertTrue(deployment.health_url(url))
        probe, = request.call_args.args
        self.assertEqual(probe.full_url, url)
        self.assertEqual(probe.get_header('User-agent'), 'AnimalTown-Azure-Deployment/1.0')


if __name__ == '__main__':
    unittest.main()
