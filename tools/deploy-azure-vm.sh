#!/bin/sh
# Azure Run Command: bash deploy-azure-vm.sh ASSET_URL SHA256 SOURCE_SHA VERSION
set -eu
exec python3 - "$@" <<'ANIMALTOWN_DEPLOY_PY'
"""Install an already verified main release; never build source on the VM."""
import datetime
import fcntl
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import time
import urllib.request
import zipfile
from zoneinfo import ZoneInfo

ROOT = Path('/opt/animaltown')
LOCK = Path('/var/lock/animaltown-deploy.lock')
HOSTNAME = 'animaltown-dev.dolphindotnet.dev'
PROJECT = 'animaltown-online-poc'
MAX_BYTES = 512 * 1024 * 1024


class DeploymentError(RuntimeError):
    pass


class WindowClosed(DeploymentError):
    pass


def require_window(now=None):
    local = (now or datetime.datetime.now(datetime.timezone.utc)).astimezone(ZoneInfo('Europe/Amsterdam'))
    if not (local.hour >= 21 or local.hour < 2):
        raise WindowClosed('Deployment is allowed only from 21:00 until 02:00 Europe/Amsterdam.')


def request(arguments):
    if len(arguments) != 4:
        raise DeploymentError('Expected ASSET_URL SHA256 SOURCE_SHA VERSION.')
    url, digest, commit, version = arguments
    if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', version):
        raise DeploymentError('Version must be numeric major.minor.patch.')
    expected = f'https://github.com/capz/AnimalTown/releases/download/v{version}/AnimalTown-server-{version}.zip'
    if url != expected:
        raise DeploymentError('Asset must be the exact capz/AnimalTown versioned GitHub server ZIP URL.')
    if not re.fullmatch(r'[0-9a-f]{64}', digest) or not re.fullmatch(r'[0-9a-f]{40}', commit):
        raise DeploymentError('Expected lowercase SHA-256 asset digest and full source SHA.')
    return url, digest, commit, version


def run(label, arguments, cwd=None, timeout=600):
    # Do not echo commands, environment variables, or connector output: these can contain secrets.
    environment = os.environ.copy()
    for name in ('ONLINE_POC_TUNNEL_TOKEN', 'TUNNEL_TOKEN', 'TUNNEL_TOKEN_FILE'):
        environment.pop(name, None)
    try:
        result = subprocess.run(arguments, cwd=cwd, env=environment, check=True, capture_output=True, text=True, timeout=timeout)
    except (OSError, subprocess.SubprocessError) as error:
        raise DeploymentError(f'{label} failed; inspect private VM service logs.') from error
    return result.stdout.strip()


def compose(settings, config):
    return ['docker', 'compose', '--project-name', PROJECT, '--env-file', str(settings), '-f', str(config)]


def running_service(service):
    container = run(f'Running {service} check', ['docker', 'ps', '--filter',
        f'label=com.docker.compose.project={PROJECT}', '--filter',
        f'label=com.docker.compose.service={service}', '--format', '{{.ID}}'], timeout=30)
    if not re.fullmatch(r'[0-9a-f]{12,64}', container):
        raise DeploymentError(f'Expected one running {service} in the existing staging stack.')
    return container


def verify_backend(config):
    backend = running_service('backend')
    files = run('Backend Compose source check', ['docker', 'inspect', '--format',
        '{{index .Config.Labels "com.docker.compose.project.config_files"}}', backend], timeout=30)
    if files != str(config):
        raise DeploymentError('Running backend Compose source differs from the expected staging release.')


def backup_database(database, settings):
    name = setting(settings, 'ONLINE_POC_DATABASE', 'animaltown')
    if not re.fullmatch(r'(animaltown|animaltown_restore_[a-z0-9]{1,24})', name):
        raise DeploymentError('Stored database name is invalid.')
    directory = ROOT / 'backups'
    directory.mkdir(mode=0o700, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=directory, prefix='town-', suffix='.dump', delete=False) as backup:
        path = Path(backup.name)
        try:
            subprocess.run(['docker', 'exec', database, 'pg_dump', '-U', 'animaltown', '-d', name, '-Fc'],
                           stdout=backup, stderr=subprocess.PIPE, check=True, timeout=600)
            with path.open('rb') as result:
                if result.read(5) != b'PGDMP' or path.stat().st_size <= 5:
                    raise DeploymentError('Database backup did not produce a PostgreSQL archive.')
        except (OSError, subprocess.SubprocessError, DeploymentError):
            path.unlink(missing_ok=True)
            raise DeploymentError('Database backup failed; live backend was left in place.') from None
    print('Persistent database backup completed before update.')


def download(url, destination):
    started = time.monotonic()
    query = urllib.request.Request(url, headers={'User-Agent': 'AnimalTown-Azure-Deployment'})
    try:
        with urllib.request.urlopen(query, timeout=30) as source, destination.open('xb') as output:
            total = 0
            while True:
                if time.monotonic() - started > 180:
                    raise DeploymentError('Release download exceeded its deadline.')
                chunk = source.read(1024 * 1024)
                if not chunk:
                    break
                total += len(chunk)
                if total > MAX_BYTES:
                    raise DeploymentError('Release ZIP exceeds the deployment size limit.')
                output.write(chunk)
    except (OSError, ValueError) as error:
        raise DeploymentError('Could not download the GitHub release ZIP.') from error


def unpack(archive, destination, digest, commit, version):
    with archive.open('rb') as binary:
        actual = hashlib.file_digest(binary, 'sha256').hexdigest()
    if actual != digest:
        raise DeploymentError('Release ZIP SHA-256 does not match GitHub metadata.')
    with zipfile.ZipFile(archive) as source:
        seen = set()
        total = 0
        for item in source.infolist():
            path = PurePosixPath(item.filename)
            if (not item.filename or '\\' in item.filename or path.is_absolute()
                    or '..' in path.parts or ':' in item.filename or '\x00' in item.filename
                    or str(path) in seen or stat.S_IFMT(item.external_attr >> 16) not in (0, stat.S_IFREG, stat.S_IFDIR)):
                raise DeploymentError('Release ZIP contains an unsafe or duplicate entry.')
            seen.add(str(path))
            total += item.file_size
            if total > MAX_BYTES or len(seen) > 2000:
                raise DeploymentError('Unpacked release exceeds the deployment size limit.')
        destination.mkdir()
        for item in source.infolist():
            target = destination / item.filename
            if item.is_dir():
                target.mkdir(parents=True, exist_ok=True)
            else:
                target.parent.mkdir(parents=True, exist_ok=True)
                with source.open(item) as incoming, target.open('xb') as outgoing:
                    shutil.copyfileobj(incoming, outgoing)
    validate_release(destination, commit, version)


def validate_release(destination, commit, version):
    for name in ('AnimalTown.Server.dll', 'AnimalTown.Server.runtimeconfig.json', 'Schema.sql', 'BUILD.txt', 'online-poc.ps1', 'online.compose.yml'):
        if not (destination / name).is_file():
            raise DeploymentError(f'Release ZIP is missing {name}.')
    lines = (destination / 'BUILD.txt').read_text().splitlines()
    for prefix, value in (('Version: ', version), ('Server source: ', commit), ('Dirty: ', 'False')):
        if [line for line in lines if line.startswith(prefix)] != [prefix + value]:
            raise DeploymentError('Release BUILD.txt does not match the clean requested source and version.')
    if not re.search(r'^name: animaltown-online-poc\s*$', (destination / 'online.compose.yml').read_text(), re.MULTILINE):
        raise DeploymentError('Release Compose project must preserve animaltown-online-poc storage.')


def health_url(url):
    # Identify the deployment probe explicitly through the Cloudflare edge.
    probe = urllib.request.Request(url, headers={'User-Agent': 'AnimalTown-Azure-Deployment/1.0'})
    try:
        with urllib.request.urlopen(probe, timeout=5) as response:
            if response.status != 200:
                return False
            value = json.loads(response.read(4096))
            return value.get('service') == 'AnimalTown.Server' and value.get('protocol') == 1
    except (OSError, ValueError):
        return False


def setting(settings, key, default):
    for line in settings.read_text().splitlines():
        if line.startswith(f'{key}='):
            return line.split('=', 1)[1]
    return default


def healthy(settings, check_public=True):
    port = setting(settings, 'ONLINE_POC_PORT', '5190')
    if not port.isdecimal() or not 1024 <= int(port) <= 65535:
        raise DeploymentError('Stored backend port is invalid.')
    deadline = time.monotonic() + 90
    local_ready = False
    while time.monotonic() < deadline:
        local_ready = health_url(f'http://127.0.0.1:{port}/health')
        if local_ready:
            if not check_public or health_url(f'https://{HOSTNAME}/health'):
                return
        time.sleep(2)
    if local_ready:
        raise DeploymentError('Local backend was healthy, but the public staging health check failed.')
    raise DeploymentError('Local backend health check failed.')


def current_release(releases):
    current = ROOT / 'current'
    if not current.is_symlink():
        if current.exists():
            raise DeploymentError('Current release marker must be a symlink.')
        return None
    resolved = current.resolve()
    if resolved.parent != releases.resolve() or not re.fullmatch(r'[0-9a-f]{40}', resolved.name) or not (resolved / 'online.compose.yml').is_file():
        raise DeploymentError('Current release marker is invalid; refusing to alter the stack.')
    return resolved


def deploy(arguments):
    url, digest, commit, version = request(arguments)
    require_window()
    if os.geteuid() != 0:
        raise DeploymentError('Run this helper as root through Azure Run Command.')
    settings = ROOT / 'stack.env'
    source_config = ROOT / 'src/build/online.compose.yml'
    for path in (settings, source_config, ROOT / 'tunnel.token'):
        if not path.is_file() or path.stat().st_size == 0:
            raise DeploymentError(f'Existing Azure staging stack is missing {path.name}.')
    run('Docker Compose check', ['docker', 'compose', 'version'], timeout=30)
    with LOCK.open('a') as lock:
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError as error:
            raise DeploymentError('Another AnimalTown deployment is running.') from error
        run('Staging tunnel timer check', ['systemctl', 'is-active', 'animaltown-tunnel-window.timer'], timeout=30)
        database = running_service('database')
        releases = ROOT / 'releases'
        releases.mkdir(parents=True, exist_ok=True)
        old = current_release(releases)
        previous_config = old / 'online.compose.yml' if old else source_config
        verify_backend(previous_config)
        candidate = releases / commit
        if candidate.exists() or candidate.is_symlink():
            receipt = candidate / '.asset-sha256'
            if candidate.is_symlink() or not receipt.is_file() or receipt.read_text().strip() != digest:
                raise DeploymentError('Existing release does not have a matching verified asset receipt.')
            validate_release(candidate, commit, version)
        else:
            with tempfile.TemporaryDirectory(prefix='.deploy-', dir=releases) as temporary:
                staging = Path(temporary)
                archive = staging / 'server.zip'
                download(url, archive)
                unpack(archive, staging / 'release', digest, commit, version)
                require_window()
                (staging / 'release/.asset-sha256').write_text(digest + '\n')
                os.replace(staging / 'release', candidate)
        if candidate == old:
            healthy(settings)
            print(f'AnimalTown {version} ({commit}) is already current and healthy.')
            print(f'ANIMALTOWN_DEPLOY_SUCCESS {commit}')
            return
        target_config = candidate / 'online.compose.yml'
        target = compose(settings, target_config)
        run('Backend image pull', target + ['pull', 'backend'])
        require_window()
        backup_database(database, settings)
        require_window()
        # The existing database and timed Cloudflare connector keep running on the same Compose network.
        replace_backend = ['up', '-d', '--no-deps', '--no-build', '--pull', 'never', '--force-recreate', 'backend']
        try:
            run('Backend replacement', target + replace_backend)
            verify_backend(target_config)
            healthy(settings)
            marker = ROOT / '.current-next'
            marker.unlink(missing_ok=True)
            marker.symlink_to(candidate)
            os.replace(marker, ROOT / 'current')
        except Exception as error:
            if isinstance(error, DeploymentError):
                print(f'Candidate check failed: {error}', file=sys.stderr)
            try:
                run('Previous backend replacement', compose(settings, previous_config) + replace_backend)
                verify_backend(previous_config)
                healthy(settings, check_public=False)
                print('Previous backend restarted. Database and tunnel were retained.', file=sys.stderr)
            except DeploymentError:
                print('Previous backend restart failed. Keep the database backup for manual recovery.', file=sys.stderr)
            raise DeploymentError('Deployment failed. The current release marker was retained.') from error
        print(f'Deployed AnimalTown {version} ({commit}). Local and staging health checks passed.')
        print(f'ANIMALTOWN_DEPLOY_SUCCESS {commit}')


if __name__ == '__main__':
    try:
        deploy(sys.argv[1:])
    except WindowClosed as error:
        print(f'AnimalTown deployment deferred: {error}')
        print('ANIMALTOWN_DEPLOY_DEFERRED')
    except Exception as error:
        print(f'AnimalTown deployment failed: {error}', file=sys.stderr)
        sys.exit(1)
ANIMALTOWN_DEPLOY_PY
