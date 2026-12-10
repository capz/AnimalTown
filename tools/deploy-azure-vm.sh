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
TOKEN = Path('/etc/animaltown/cloudflare-tunnel.token')
LOCK = Path('/var/lock/animaltown-deploy.lock')
HOSTNAME = 'animaltown.dolphindotnet.dev'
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


def launcher(release, action):
    arguments = ['pwsh', '-NoLogo', '-NoProfile', '-NonInteractive', '-File', str(release / 'online-poc.ps1'), '-Action', action]
    if action == 'Start':
        arguments += ['-EnablePlay', '-TunnelHostname', HOSTNAME]
    run(f'Backend {action.lower()}', arguments, cwd=release)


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
    try:
        with urllib.request.urlopen(url, timeout=5) as response:
            if response.status != 200:
                return False
            value = json.loads(response.read(4096))
            return value.get('service') == 'AnimalTown.Server' and value.get('protocol') == 1
    except (OSError, ValueError):
        return False


def healthy(data):
    port = '5190'
    for line in (data / 'private.env').read_text().splitlines():
        if line.startswith('ONLINE_POC_PORT='):
            port = line.split('=', 1)[1]
    if not port.isdecimal() or not 1024 <= int(port) <= 65535:
        raise DeploymentError('Stored backend port is invalid.')
    deadline = time.monotonic() + 90
    while time.monotonic() < deadline:
        if health_url(f'http://127.0.0.1:{port}/health') and health_url(f'https://{HOSTNAME}/health'):
            return
        time.sleep(2)
    raise DeploymentError('Candidate failed local/public AnimalTown health checks.')


def current_release(releases):
    current = ROOT / 'current'
    if not current.is_symlink():
        if current.exists():
            raise DeploymentError('Current release marker must be a symlink.')
        return None
    resolved = current.resolve()
    if resolved.parent != releases.resolve() or not re.fullmatch(r'[0-9a-f]{40}', resolved.name) or not (resolved / 'online-poc.ps1').is_file():
        raise DeploymentError('Current release marker is invalid; refusing to alter the stack.')
    return resolved


def deploy(arguments):
    url, digest, commit, version = request(arguments)
    require_window()
    if os.geteuid() != 0:
        raise DeploymentError('Run this helper as root through Azure Run Command.')
    for tool in ('docker', 'pwsh'):
        if not shutil.which(tool):
            raise DeploymentError(f'Install {tool} on the VM before deployment.')
    if not TOKEN.is_file() or TOKEN.is_symlink() or not TOKEN.read_text().strip():
        raise DeploymentError('Provision /etc/animaltown/cloudflare-tunnel.token privately before deployment.')
    run('Docker daemon check', ['docker', 'info'], timeout=30)
    run('Docker Compose check', ['docker', 'compose', 'version'], timeout=30)
    with LOCK.open('a') as lock:
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError as error:
            raise DeploymentError('Another AnimalTown deployment is running.') from error
        releases = ROOT / 'releases'
        releases.mkdir(parents=True, exist_ok=True)
        old = current_release(releases)
        if old is None and run('Existing stack check', ['docker', 'ps', '-a', '--filter', f'label=com.docker.compose.project={PROJECT}', '--format', '{{.ID}}'], timeout=30):
            raise DeploymentError('An untracked AnimalTown stack exists; record its release before deploying.')
        candidate = releases / commit
        if candidate == old:
            validate_release(candidate, commit, version)
            if (candidate / '.asset-sha256').read_text().strip() != digest:
                raise DeploymentError('Current release asset digest does not match the requested release.')
            healthy(releases / 'AnimalTown-online-data')
            print(f'AnimalTown {version} ({commit}) is already current and healthy.')
            print(f'ANIMALTOWN_DEPLOY_SUCCESS {commit}')
            return
        if candidate.exists() or candidate.is_symlink():
            if candidate.is_symlink() or not candidate.is_dir() or not (candidate / '.asset-sha256').is_file():
                raise DeploymentError('Existing candidate has no verified asset receipt; inspect it before deployment.')
            if (candidate / '.asset-sha256').read_text().strip() != digest:
                raise DeploymentError('Existing candidate digest differs from the requested release.')
            validate_release(candidate, commit, version)
        else:
            with tempfile.TemporaryDirectory(prefix='.deploy-', dir=releases) as temporary:
                staging = Path(temporary)
                archive = staging / 'server.zip'
                download(url, archive)
                unpack(archive, staging / 'release', digest, commit, version)
                require_window()  # A slow download must never move a deployment past the window.
                (staging / 'release/.asset-sha256').write_text(digest + '\n')
                os.replace(staging / 'release', candidate)
        data = releases / 'AnimalTown-online-data'
        if data.is_symlink():
            raise DeploymentError('Persistent settings directory must not be a symlink.')
        data.mkdir(mode=0o700, exist_ok=True)
        if (data / 'cloudflare-tunnel.token').is_symlink():
            raise DeploymentError('Persistent connector token must not be a symlink.')
        require_window()
        if old:
            launcher(old, 'Backup')
            print('Persistent database backup completed before update.')
        require_window()
        token = data / 'cloudflare-tunnel.token'
        token.write_text(TOKEN.read_text().strip() + '\n')
        token.chmod(0o600)
        stopped = False
        try:
            stopped = True
            if old:
                launcher(old, 'Stop')
            require_window()  # Stop and backup can take time; recovery remains allowed outside the window.
            launcher(candidate, 'Start')
            healthy(data)
            marker = ROOT / '.current-next'
            if marker.exists() or marker.is_symlink():
                marker.unlink()
            marker.symlink_to(candidate)
            os.replace(marker, ROOT / 'current')
        except Exception as error:
            if stopped:
                try:
                    launcher(candidate, 'Stop')
                except DeploymentError:
                    print('Candidate stop failed; inspect the private VM service logs.', file=sys.stderr)
                if old:
                    try:
                        launcher(old, 'Start')
                        healthy(data)
                        print('Previous application restarted; database was retained without restoration.', file=sys.stderr)
                    except Exception:
                        print('Previous application restart failed; manual recovery is required. Database was retained.', file=sys.stderr)
                else:
                    # The initial guard proved this project had no containers before this
                    # rollout. Remove our failed first stack so its stopped containers do
                    # not look like an untracked installation on retry. Never remove volumes.
                    try:
                        run('Failed first rollout cleanup', [
                            'docker', 'compose', '--project-name', PROJECT,
                            '--env-file', str(data / 'private.env'), '-f', str(candidate / 'online.compose.yml'),
                            '--profile', 'internet', '--profile', 'named-internet', 'down',
                        ], cwd=candidate)
                        print('Failed first rollout containers removed; persistent database volume was retained.', file=sys.stderr)
                    except DeploymentError:
                        print('First rollout container cleanup failed; inspect the stack before retrying. Persistent data was retained.', file=sys.stderr)
                print('Database schema changes may prevent application rollback; retain the backup for manual recovery.', file=sys.stderr)
            raise DeploymentError('Deployment failed; current release marker was not changed.') from error
        print(f'Deployed AnimalTown {version} ({commit}); local and public health checks passed.')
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
