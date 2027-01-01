# Builds Straznik for Android with the Android SDK and a JDK. No Gradle, no libraries, nothing is downloaded.
#   python android/build.py                 the app: android/out/Straznik.apk
#   python android/build.py --tests         also Decoy.apk, a harmless stand-in for a trojan, for test.py
#   python android/build.py --rules         only the tests that need no Android
#   python android/build.py --compare FILE  builds the app and tells whether a downloaded Straznik.apk holds exactly the same
# Signed with the debug key of this computer, or with the key from STRAZNIK_KEYSTORE, STRAZNIK_KEY_ALIAS and STRAZNIK_KEY_PASS.
import glob, hashlib, os, re, shutil, subprocess, sys, zipfile
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'out')
API, MIN = 35, 26
WINDOWS = os.name == 'nt'
# The key of the published versions. The key itself is not in this repository and not on GitHub.
CERTIFICATE = '9c3a866de7550543bff4947a860f4848b5050bf5ad5087d48119014e90e6072f'


def sdk():
    for d in (os.environ.get('ANDROID_HOME'), os.environ.get('ANDROID_SDK_ROOT'), os.path.join(os.environ.get('LOCALAPPDATA', ''), 'Android', 'Sdk'), os.path.expanduser('~/Android/Sdk'), os.path.expanduser('~/Library/Android/sdk')):
        if d and os.path.isfile(os.path.join(d, 'platforms', 'android-%d' % API, 'android.jar')):
            return d
    sys.exit('Android SDK with platform android-%d not found. Set ANDROID_HOME.' % API)


SDK = sdk()
PLATFORM = os.path.join(SDK, 'platforms', 'android-%d' % API, 'android.jar')
TOOLS = sorted(glob.glob(os.path.join(SDK, 'build-tools', '3[5-9]*')))[0]


def run(*args):
    r = subprocess.run([str(a) for a in args], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding='utf-8', errors='replace')
    if r.returncode:
        sys.exit('%s\n%s' % (os.path.basename(str(args[0])), r.stdout))
    return r.stdout


def java_tool(name):
    home = os.environ.get('JAVA_HOME')
    return os.path.join(home, 'bin', name + ('.exe' if WINDOWS else '')) if home else name


def native(name):
    return os.path.join(TOOLS, name + ('.exe' if WINDOWS else ''))


def javac(sources, classes):
    shutil.rmtree(classes, ignore_errors=True)
    os.makedirs(classes)
    boot = os.pathsep.join([PLATFORM, os.path.join(TOOLS, 'core-lambda-stubs.jar')])
    run(java_tool('javac'), '-encoding', 'UTF-8', '-source', '8', '-target', '8', '-Xlint:-options', '-bootclasspath', boot, '-d', classes, *sources)


def java_files(*dirs):
    return sorted(f for d in dirs for f in glob.glob(os.path.join(d, '**', '*.java'), recursive=True))


def key():
    if os.environ.get('STRAZNIK_KEYSTORE'):
        return ['--ks', os.environ['STRAZNIK_KEYSTORE'], '--ks-key-alias', os.environ['STRAZNIK_KEY_ALIAS'], '--ks-pass', 'env:STRAZNIK_KEY_PASS', '--key-pass', 'env:STRAZNIK_KEY_PASS']
    store = os.path.expanduser('~/.android/debug.keystore')
    if not os.path.isfile(store):
        os.makedirs(os.path.dirname(store), exist_ok=True)
        run(java_tool('keytool'), '-genkeypair', '-keystore', store, '-storepass', 'android', '-keypass', 'android', '-alias', 'androiddebugkey', '-keyalg', 'RSA', '-keysize', '2048', '-validity', '10000', '-dname', 'CN=Android Debug,O=Android,C=US')
    return ['--ks', store, '--ks-key-alias', 'androiddebugkey', '--ks-pass', 'pass:android', '--key-pass', 'pass:android']


def apk(name, folder, assets=()):
    work = os.path.join(OUT, 'work', name)
    shutil.rmtree(work, ignore_errors=True)
    os.makedirs(os.path.join(work, 'assets'))
    for a in assets:
        shutil.copy(a, os.path.join(work, 'assets'))
    flat, gen, classes, base = os.path.join(work, 'res.zip'), os.path.join(work, 'gen'), os.path.join(work, 'classes'), os.path.join(work, 'base.apk')
    os.makedirs(gen)
    link = [native('aapt2'), 'link', '-I', PLATFORM, '--manifest', os.path.join(folder, 'AndroidManifest.xml'), '--java', gen, '-A', os.path.join(work, 'assets'), '--min-sdk-version', MIN, '--target-sdk-version', API, '-o', base]
    if os.path.isdir(os.path.join(folder, 'res')):
        run(native('aapt2'), 'compile', '--dir', os.path.join(folder, 'res'), '-o', flat)
        link.append(flat)
    run(*link)
    javac(java_files(os.path.join(folder, 'src'), gen), classes)
    jar = os.path.join(work, 'classes.jar')
    with zipfile.ZipFile(jar, 'w') as z:
        for f in sorted(glob.glob(os.path.join(classes, '**', '*.class'), recursive=True)):
            z.write(f, os.path.relpath(f, classes).replace(os.sep, '/'))
    d8 = [java_tool('java'), '-cp', os.path.join(TOOLS, 'lib', 'd8.jar'), 'com.android.tools.r8.D8', '--release', '--min-api', MIN, '--lib', PLATFORM, '--output', work]
    run(*(d8 + [jar]))
    with zipfile.ZipFile(base, 'a', zipfile.ZIP_DEFLATED) as z:
        z.write(os.path.join(work, 'classes.dex'), 'classes.dex')
    aligned, out = os.path.join(work, 'aligned.apk'), os.path.join(OUT, name + '.apk')
    run(native('zipalign'), '-f', '-p', '4', base, aligned)
    run(java_tool('java'), '-jar', os.path.join(TOOLS, 'lib', 'apksigner.jar'), 'sign', *key(), '--min-sdk-version', MIN, '--v1-signing-enabled', 'false', '--v4-signing-enabled', 'false', '--out', out, aligned)
    print('%s  %d KB' % (os.path.relpath(out), os.path.getsize(out) // 1024))


# Both languages must have the same texts with the same gaps to fill in, and every text must be used.
def check_texts():
    def read(folder):
        found = {}
        for e in ET.parse(os.path.join(HERE, 'res', folder, 'strings.xml')).getroot():
            parts = [(e.get('name'), e)] if e.tag == 'string' else [(e.get('name') + '/' + i.get('quantity'), i) for i in e]
            for k, v in parts:
                found[k] = ''.join(v.itertext())
        return found
    en, pl = read('values'), read('values-pl')
    code = ''.join(open(f, encoding='utf-8').read() for f in java_files(os.path.join(HERE, 'src')))
    code += open(os.path.join(HERE, 'AndroidManifest.xml'), encoding='utf-8').read()
    bad = ['not translated: ' + k for k in en if k not in pl and '/' not in k] + ['only in Polish: ' + k for k in pl if k.split('/')[0] not in {e.split('/')[0] for e in en}]
    gaps = lambda t: sorted(re.findall(r'%(?:\d\$)?[sd]', t))
    bad += ['different gaps: ' + k for k in en if k in pl and gaps(en[k]) != gaps(pl[k])]
    names = {k.split('/')[0] for k in en}
    bad += ['unused: ' + n for n in sorted(names) if not re.search(r'\b(string|plurals)[./]%s\b' % n, code)]
    print('%d texts, %d problems' % (len(names), len(bad)))
    if bad:
        sys.exit('\n'.join(bad))


# The promise anybody can check: an app without this permission cannot connect to anything.
def check_promise():
    allowed = run(native('aapt2'), 'dump', 'permissions', os.path.join(OUT, 'Straznik.apk'))
    if 'android.permission.INTERNET' in allowed:
        sys.exit('Straznik must not have the INTERNET permission')
    print('no INTERNET permission')


# The published file is signed on the computer of the author. So anybody can check that it was made from this source code:
# everything inside except the signature has to be the same, byte by byte.
def compare(published):
    def inside(path):
        with zipfile.ZipFile(path) as z:
            names = z.namelist()
            if len(names) != len(set(names)):
                sys.exit('the same name twice in ' + path)
            return {n: hashlib.sha256(z.read(n)).hexdigest() for n in names}
    ours, theirs = inside(os.path.join(OUT, 'Straznik.apk')), inside(published)
    other = sorted(n for n in set(ours) | set(theirs) if ours.get(n) != theirs.get(n))
    if other:
        sys.exit('different from this source code: ' + ', '.join(other))
    print('%d files inside, all the same as built from this source code' % len(ours))
    signer = re.findall(r'certificate SHA-256 digest: (\w+)', run(java_tool('java'), '-jar', os.path.join(TOOLS, 'lib', 'apksigner.jar'), 'verify', '--print-certs', published))
    if signer != [CERTIFICATE]:
        sys.exit('signed with another key: %s' % signer)
    print('signed with the key of Straznik')


def rules():
    classes = os.path.join(OUT, 'work', 'rules')
    shutil.rmtree(classes, ignore_errors=True)
    os.makedirs(classes)
    src = os.path.join(HERE, 'src', 'io', 'github', 'grypa_jj', 'straznik')
    run(java_tool('javac'), '-encoding', 'UTF-8', '-d', classes, os.path.join(src, 'Rules.java'), os.path.join(HERE, 'test', 'rules', 'RulesTest.java'))
    print(run(java_tool('java'), '-cp', classes, 'io.github.grypa_jj.straznik.RulesTest').strip())


if __name__ == '__main__':
    os.makedirs(OUT, exist_ok=True)
    rules()
    if '--rules' not in sys.argv:
        check_texts()
        apk('Straznik', HERE, [os.path.join(HERE, '..', 'look', 'cat.xaml')])
        check_promise()
        if '--compare' in sys.argv:
            compare(sys.argv[sys.argv.index('--compare') + 1])
        if '--tests' in sys.argv:
            apk('Decoy', os.path.join(HERE, 'decoy'))
