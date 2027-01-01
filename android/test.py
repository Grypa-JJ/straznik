# Tests Straznik for Android on an emulator, the way a person would use it: installs it, taps its buttons and plays a trojan with Decoy.apk.
#   python android/build.py --tests && python android/test.py [--serial emulator-5554] [--shots FOLDER] [--part guard,trojan]
# Only on an emulator: it installs apps and changes settings.
import os, re, subprocess, sys, time
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
APP, DECOY = 'io.github.grypa_jj.straznik', 'io.github.grypa_jj.decoy'


def option(name, otherwise=None):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else otherwise


SERIAL, SHOTS = option('--serial', 'emulator-5554'), option('--shots')
SDK = os.environ.get('ANDROID_HOME') or os.path.join(os.environ.get('LOCALAPPDATA', ''), 'Android', 'Sdk')
ADB = os.path.join(SDK, 'platform-tools', 'adb')
if not SERIAL.startswith('emulator-'):
    sys.exit('Only on an emulator')
bad = []


def adb(*args, binary=False):
    r = subprocess.run([ADB, '-s', SERIAL] + [str(a) for a in args], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=90)
    return r.stdout if binary else r.stdout.decode('utf-8', 'replace').replace('\r', '')


def shell(line):
    return adb('shell', line).strip()


def check(what, ok, seen=''):
    print(('OK    ' if ok else 'FAIL  ') + what + ('' if ok or not seen else '\n      ' + str(seen)[:7000]), flush=True)
    if not ok:
        bad.append(what)
        shot('fail-%d' % len(bad))


def until(ready, seconds=12):
    end = time.time() + seconds
    while True:
        v = ready()
        if v or time.time() > end:
            return v
        time.sleep(0.4)


def screen():
    for _ in range(4):
        raw = adb('exec-out', 'uiautomator dump /dev/tty', binary=True).decode('utf-8', 'replace')
        end = raw.find('</hierarchy>')
        if end > 0:
            return [n for n in ET.fromstring(raw[raw.index('<hierarchy'):end + 12]).iter('node')]
        time.sleep(0.5)
    return []


def words():
    return ' | '.join(n.get('text') or '' for n in screen() if n.get('text'))


def sees(*parts, seconds=12):
    return until(lambda: (lambda w: w if all(p in w for p in parts) else '')(words()), seconds)


def tap(text, seconds=10, exact=True):
    def find():
        for n in screen():
            if any(t and (t.lower() == text.lower() if exact else text in t) for t in (n.get('text'), n.get('content-desc'))):
                return n.get('bounds')
    b = until(find, seconds)
    if not b:
        check('there is "%s" to tap' % text, False, words())
        return False
    x1, y1, x2, y2 = map(int, re.findall(r'\d+', b))
    shell('input tap %d %d' % ((x1 + x2) // 2, (y1 + y2) // 2))
    time.sleep(0.7)
    return True


def shot(name):
    if SHOTS:
        os.makedirs(SHOTS, exist_ok=True)
        with open(os.path.join(SHOTS, name + '.png'), 'wb') as f:
            f.write(adb('exec-out', 'screencap', '-p', binary=True))


def notes():
    return '\n'.join(re.findall(r'(?:android\.title|android\.text|android\.bigText)=\w* ?\(?(.*?)\)?$', shell('dumpsys notification --noredact | grep -A60 "pkg=%s"' % APP), re.M))


answers = []        # what the decoy said and when, to see how long a door stood open


def online():
    asked = time.time()
    say = re.search(r'data="(.*?)"', shell('am broadcast -n %s/.Try' % DECOY) + ' data=""').group(1)
    answers.append((asked, time.time(), say))
    return say


def history(since):
    lines, last = '', None
    for a, b, say in answers:
        if a >= since - 1 and say != last:
            lines += '\n      asked after %.0f s, answered after %.0f s: %s' % (a - since, b - since, say or 'nothing')
            last = say
    return lines


def show():
    shell('am start -n %s/.MainActivity' % APP)
    time.sleep(1)


def fresh():
    shell('logcat -b crash -c')
    adb('uninstall', DECOY)
    adb('uninstall', APP)
    shell('settings delete secure enabled_accessibility_services')
    print(adb('install', os.path.join(HERE, 'out', 'Straznik.apk')).strip().splitlines()[-1])
    shell('input keyevent KEYCODE_WAKEUP')
    shell('wm dismiss-keyguard')


API = int(shell('getprop ro.build.version.sdk'))
print('Android API', API)


def guard():
    fresh()
    check('the guard sleeps at first', (show(), sees('I am asleep', 'Start guarding'))[1], words())
    shot('asleep')
    if API >= 33:
        shell('pm grant %s android.permission.POST_NOTIFICATIONS' % APP)
    tap('Start guarding')
    check('the guard wakes up', sees('All quiet'), words())
    check('a notification says so', until(lambda: 'On guard' in notes()), notes())
    shot('calm')
    tap('Let me cut apps off')
    check('the question about the VPN is explained first', sees('leads nowhere'))
    shot('vpn')
    tap('Next')
    check('Android asks about the VPN', until(lambda: any(n.get('package') == 'com.android.vpndialogs' for n in screen())), words())
    tap('OK')
    check('nobody is cut off', sees('Nobody is cut off'), words())


# A new app from outside a store that wants to read the screen and has no icon.
def trojan():
    adb('install', os.path.join(HERE, 'out', 'Decoy.apk'))
    check('a new app from outside a store is held', until(lambda: 'go online?' in notes(), 20), notes())
    check('it has no internet', until(lambda: online() == 'no connection, no name', 20), online())
    show()
    check('the window asks', sees('May Settings go online?'), words())
    shot('ask')
    tap('Let it online')
    check('after a yes it has internet', until(lambda: online() == 'connected, name found', 20), online())
    shell('settings put secure enabled_accessibility_services %s/.Reader' % DECOY)
    shell('settings put secure accessibility_enabled 1')
    check('reading the screen is an alarm', until(lambda: 'can now read your screen' in notes(), 20), notes())
    check('and it loses the internet at once', until(lambda: online() == 'no connection, no name', 20), online())
    show()
    check('the window shows the alarm', sees('Settings can now read your screen'), words())
    shot('alarm')
    tap('Show')
    check('the card says why', sees('Looks dangerous', 'uses the name of an app that came with the phone', 'no icon'), words())
    shot('card')
    shell('settings delete secure enabled_accessibility_services')
    show()
    shell('input keyevent KEYCODE_BACK')
    check('the alarm ends when the app cannot read the screen any more', until(lambda: 'can now read your screen' not in words().split('Today')[0], 15), words())
    adb('uninstall', DECOY)
    check('a removed app is forgotten', sees('Uninstalled: Settings', seconds=20) or sees('All quiet'), words())


# Every page in both languages, dark and with big letters. The pictures are for people; here it only matters that the pages open.
def pages():
    looks = [('en', 'no', '1.0'), ('pl', 'no', '1.0'), ('pl', 'yes', '1.5')] if API >= 33 else [('en', 'no', '1.0'), ('en', 'yes', '1.5')]
    names = {'en': ('On duty', 'Apps', 'Events', 'Phone', 'What I cannot do'), 'pl': ('Na warcie', 'Aplikacje', 'Zdarzenia', 'Telefon', 'Czego nie umiem')}
    adb('install', os.path.join(HERE, 'out', 'Decoy.apk'))
    until(lambda: 'Settings' in notes(), 20)
    for lang, night, size in looks:
        if API >= 33:
            shell('cmd locale set-app-locales %s --locales %s' % (APP, lang))
        shell('cmd uimode night %s; settings put system font_scale %s' % (night, size))
        show()
        opened = []
        for i, name in enumerate(names[lang][:4]):
            tap(name)
            opened.append(name in words())
            shot('%s-%s-%d' % (lang, 'night' if night == 'yes' else 'day', i))
            if i == 1:
                tap('Settings')            # the decoy uses this name
                opened.append(DECOY in words())
                shot('%s-%s-card' % (lang, 'night' if night == 'yes' else 'day'))
                shell('input keyevent KEYCODE_BACK')
        for _ in range(5):
            shell('input swipe 500 1500 500 300 200')
        opened.append(names[lang][4] in words())
        shot('%s-%s-4' % (lang, 'night' if night == 'yes' else 'day'))
        check('all pages open: %s, dark %s, letters %s' % (lang, night, size), all(opened), opened)
    shell('cmd uimode night no; settings put system font_scale 1.0')
    adb('uninstall', DECOY)
    if API >= 33:
        shell('cmd locale set-app-locales %s --locales en' % APP)


def camera():
    adb('install', os.path.join(HERE, 'out', 'Decoy.apk'))
    shell('pm grant %s android.permission.CAMERA' % DECOY)
    taken = lambda: re.search(r'Device \d+ is open', shell('dumpsys media.camera'))
    shell('am start -n %s/.Shoot --ei seconds 6' % DECOY)
    if not until(taken, 8):
        print('      no camera on this emulator, skipped')
    elif not (time.sleep(3.5) or taken()):
        print('      the camera of this emulator gives up after a moment, skipped\n' + shell('dumpsys media.camera | grep -iE "connect|error|died" | head -8; logcat -d | grep -iE "camera" | grep -iE "error|fail" | tail -8'))
    else:
        until(lambda: not taken(), 15)
        show()
        tap('Events')
        check('the use of the camera is written down', sees('The camera was used', 'Android does not say by whom'), words())
        if bad:
            print(shell('dumpsys media.camera | grep -iE "connect|is open|is closed|listener" | head -12'))
        check('with the screen on there is no alarm', 'the screen is off' not in notes(), notes())
        shell('am start -n %s/.Shoot --ei seconds 20 --ez stay true' % DECOY)
        until(taken, 8)
        shell('input keyevent KEYCODE_SLEEP')
        check('the camera with a dark screen is an alarm', until(lambda: 'The camera is on, and the screen is off' in notes(), 20), notes())
        shell('input keyevent KEYCODE_WAKEUP')
        shell('wm dismiss-keyguard')
    adb('uninstall', DECOY)


def restart():
    shell('am force-stop %s' % APP)
    check('the guard returns when the window opens', (show(), until(lambda: 'On guard' in notes()))[1], notes())


def start_again(how):
    adb('install', os.path.join(HERE, 'out', 'Decoy.apk'))
    check('the app is held before the restart', until(lambda: 'go online?' in notes(), 30) and until(lambda: online() == 'no connection, no name', 60), notes() + history(0))
    how()
    until(lambda: shell('getprop sys.boot_completed') != '1', 40)
    until(lambda: shell('getprop sys.boot_completed') == '1', 150)
    up = time.time()
    check('the guard returns after a restart of the phone', until(lambda: 'On guard' in notes(), 90), notes())
    back = time.time()
    print('      %.0f s after the start of the phone' % (back - up))
    return back


def vpn_log():
    return shell('appops get %s ACTIVATE_VPN' % APP) + '\n' + shell('logcat -d -s Straznik Vpn VpnJni | tail -20')


# After the phone starts again nobody opens the window, and an app that was cut off must still have no internet.
def reboot():
    back = start_again(lambda: shell('svc power reboot'))
    shut = until(lambda: online() == 'no connection, no name', 60)
    print('      the door after the return of the guard:' + history(back))
    check('and the door is closed again', shut, notes() + '\n' + vpn_log())
    adb('uninstall', DECOY)


# The battery was pulled out a moment after the first start. Android may have forgotten that the VPN was allowed, and then the guard has to say so.
def crash():
    back = start_again(lambda: adb('reboot'))
    gone = 'I cannot cut apps off any more'
    until(lambda: gone in notes() or online() == 'no connection, no name', 60)
    if gone in notes():
        print('      Android forgot the permission for the VPN')
        show()
        check('the window says that the door is open', sees(gone, 'Let me cut apps off'), words())
        shot('taken-back')
        tap('Let me cut apps off')
        tap('Next')
        tap('OK')
        check('the alarm about the VPN ends', until(lambda: gone not in notes(), 15), notes())
    check('after that the door is closed', until(lambda: online() == 'no connection, no name', 60), notes() + history(back) + '\n' + vpn_log())
    adb('uninstall', DECOY)


# Every start of the program is a new chance for Android to answer differently. In Android 11 it refuses to say whether there is a VPN
# when the proxy of the phone changes at the very moment when the program starts. So this test changes it all the time.
def often():
    adb('install', os.path.join(HERE, 'out', 'Decoy.apk'))
    check('the app is held', until(lambda: 'go online?' in notes(), 30) and until(lambda: online() == 'no connection, no name', 60), notes() + history(0))
    shell('logcat -c')
    open_doors = 0
    for _ in range(15):
        shell('am force-stop %s; (for i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20; do settings put global http_proxy 127.0.0.1:$i; done) & am start -n %s/.MainActivity; wait' % (APP, APP))
        open_doors += not until(lambda: 'the door is closed' in shell('logcat -d -s Straznik --pid=$(pidof %s)' % APP), 15)
    shell('settings put global http_proxy :0')
    old = shell('logcat -d -s Straznik').count('in the old way')
    print('      Android refused to answer %d times in 15 starts' % old)
    check('the door closes after every start', not open_doors, '%d times open\n' % open_doors + shell('logcat -d -s Straznik | tail -20'))
    check('the app is still cut off', until(lambda: online() == 'no connection, no name', 60), history(0))
    adb('uninstall', DECOY)


for name, part in (('guard', guard), ('trojan', trojan), ('pages', pages), ('camera', camera), ('restart', restart), ('reboot', reboot), ('crash', crash), ('often', often)):
    if name in option('--part', name).split(','):
        print('--', name)
        part()
crashed = shell('logcat -d -b crash | grep -A12 %s' % APP)
check('nothing crashed', not crashed, crashed)
print('ALL OK' if not bad else 'FAILED: %d' % len(bad))
sys.exit(1 if bad else 0)
