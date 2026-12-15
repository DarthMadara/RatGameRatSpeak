"""Publish approved assets without a build; never replace releases or tags."""
import hashlib
import io
import json
import os
import pathlib
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile

root = pathlib.Path.cwd()
release_dir = root / sys.argv[1]
settings = json.loads((release_dir / 'GITHUB-RELEASE-SETTINGS.json').read_text())
approved = json.loads((release_dir / 'APPROVED-CONTENTS.json').read_text())
repository = settings['repository']
assert repository == os.environ['GITHUB_REPOSITORY']
assert repository in {'DarthMadara/RatGamePublicMatchmaking', 'DarthMadara/RatGameRatSpeak'}
commit = os.environ['GITHUB_SHA']
api_base = 'https://api.github.com/repos/' + repository

def digest(data):
    return hashlib.sha256(data).hexdigest().upper()

def api(path, method='GET', data=None, content_type='application/json'):
    url = path if path.startswith('https://') else api_base + path
    assert urllib.parse.urlparse(url).hostname in {'api.github.com', 'uploads.github.com'}
    raw = json.dumps(data).encode() if isinstance(data, dict) else data
    headers = {'Authorization': 'Bearer ' + os.environ['GH_TOKEN'], 'Accept': 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28', 'User-Agent': 'Madara-approved-release', 'Content-Type': content_type}
    with urllib.request.urlopen(urllib.request.Request(url, data=raw, method=method, headers=headers), timeout=90) as response:
        return json.load(response)

def collection(path):
    result = []
    for page in range(1, 101):
        rows = api(path + '?per_page=100&page=' + str(page))
        result.extend(rows)
        if len(rows) < 100:
            return result
    raise RuntimeError('Pagination exceeded expected repository size')

def release_identity(release):
    fields = ['id', 'tag_name', 'target_commitish', 'name', 'body', 'draft', 'prerelease', 'published_at']
    result = {field: release.get(field) for field in fields}
    result['assets'] = [{key: asset.get(key) for key in ['id', 'name', 'size', 'digest', 'browser_download_url']} for asset in release['assets']]
    return result

# Freeze checks: hash exact file bytes, inspect archive contents, never extract/build.
zip_path = release_dir / approved['ZIP']
zip_bytes = zip_path.read_bytes()
assert digest(zip_bytes) == approved['SHA256']
checksum_path = release_dir / (approved['ZIP'] + '.sha256')
checksum = checksum_path.read_text().strip().split('  ', 1)
assert checksum == [approved['SHA256'], approved['ZIP']]
assert set(settings['assets']) == {zip_path.name, checksum_path.name}
for source in approved['Source']:
    assert digest((root / source['Path']).read_bytes()) == source['SHA256'], source['Path']
with zipfile.ZipFile(io.BytesIO(zip_bytes)) as archive:
    assert archive.testzip() is None
    assert len(archive.namelist()) == len(approved['Files'])
    assert set(archive.namelist()) == {row['Path'] for row in approved['Files']}
    for row in approved['Files']:
        assert digest(archive.read(row['Path'])) == row['SHA256'], row['Path']
notes = (release_dir / settings['body_file']).read_text(encoding='utf-8')
assert approved['SHA256'] in notes and 'Madara' in notes and 'MIT' in notes
before_releases = {row['id']: release_identity(row) for row in collection('/releases')}
before_tags = {row['name']: row['commit']['sha'] for row in collection('/tags')}
assert settings['tag_name'] not in before_tags, 'Refusing to replace an existing tag'
assert not any(row['tag_name'] == settings['tag_name'] for row in before_releases.values()), 'Refusing to replace an existing release'
release = api('/releases', 'POST', dict(tag_name=settings['tag_name'], target_commitish=commit, name=settings['name'], body=notes, draft=True, prerelease=settings['prerelease']))
for path in [zip_path, checksum_path]:
    content_type = 'application/zip' if path.suffix == '.zip' else 'text/plain'
    url = release['upload_url'].split('{', 1)[0] + '?name=' + urllib.parse.quote(path.name)
    asset = api(url, 'POST', path.read_bytes(), content_type)
    assert asset['state'] == 'uploaded' and asset['size'] == path.stat().st_size
    assert asset.get('digest', '').lower() == 'sha256:' + digest(path.read_bytes()).lower()
release = api('/releases/' + str(release['id']), 'PATCH', dict(draft=False, prerelease=settings['prerelease'], make_latest=settings['make_latest']))
assert not release['draft'] and release['prerelease'] == settings['prerelease']
assert release['tag_name'] == settings['tag_name'] and release['body'] == notes
assert {row['name'] for row in release['assets']} == set(settings['assets'])

# Download as an anonymous public client, hash both files, and inspect the ZIP again.
downloads = {}
for asset in release['assets']:
    url = asset['browser_download_url']
    assert urllib.parse.urlparse(url).hostname == 'github.com'
    for attempt in range(6):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'Madara-public-asset-verification'}), timeout=90) as response:
                data = response.read()
            break
        except urllib.error.HTTPError as error:
            if error.code not in {404, 429, 502, 503} or attempt == 5:
                raise
            time.sleep(3 * (attempt + 1))
    expected = (release_dir / asset['name']).read_bytes()
    assert data == expected and digest(data) == digest(expected), asset['name']
    downloads[asset['name']] = dict(URL=url, SHA256=digest(data), Bytes=len(data))
downloaded_checksum = downloads[checksum_path.name]['SHA256']
assert downloaded_checksum == digest(checksum_path.read_bytes())
after_releases = {row['id']: release_identity(row) for row in collection('/releases')}
assert all(after_releases.get(key) == value for key, value in before_releases.items()), 'Existing release metadata changed'
after_tags = {row['name']: row['commit']['sha'] for row in collection('/tags')}
assert all(after_tags.get(key) == value for key, value in before_tags.items()), 'Existing tag changed'
assert after_tags[settings['tag_name']] == commit
verification = dict(Passed=True, ReleaseURL=release['html_url'], Tag=settings['tag_name'], Commit=commit, Prerelease=release['prerelease'], Author='Madara', Rebuilt=False, PublicAnonymousDownloadVerified=True, Downloads=downloads, ExistingReleasesPreserved=len(before_releases), ExistingTagsPreserved=len(before_tags))
print(json.dumps(verification, indent=2))
with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf-8') as summary:
    summary.write('```json\n' + json.dumps(verification, indent=2) + '\n```\n')
