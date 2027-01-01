package io.github.grypa_jj.straznik;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.database.ContentObserver;
import android.hardware.camera2.CameraManager;
import android.media.AudioManager;
import android.media.AudioRecordingConfiguration;
import android.media.MediaRecorder;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkInfo;
import android.net.VpnService;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.ParcelFileDescriptor;
import android.os.PowerManager;
import android.os.SystemClock;
import android.provider.Settings;
import android.util.Log;

import java.io.IOException;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

import io.github.grypa_jj.straznik.Rules.App;
import io.github.grypa_jj.straznik.Rules.Change;
import io.github.grypa_jj.straznik.Rules.Power;
import io.github.grypa_jj.straznik.Store.Kind;

// Runs all the time with a notification. It notices new apps and new powers, and holds the door to the internet closed for the apps that were cut off.
// That door is a VPN connection to nowhere: only the apps that were cut off are sent into it, and nobody reads what arrives there.
public final class Guard extends VpnService {
    static final String STOP = "stop", LET = "let", KEEP = "keep", CUT = "cut", SEEN = "seen", DOOR = "door", APP = "app";
    static final int ME = 1; private static final long EVERY = 15 * 60000L, LONG = 8000, SHORT = 3000;
    static volatile boolean awake, closed;            // closed: the door is really closed for somebody

    private Store store; private Handler main, back; private HandlerThread thread; private ParcelFileDescriptor door; private Set<String> behind = new HashSet<>();
    private final Set<String> cameras = new HashSet<>(); private long cameraSince, microphoneSince; private String cameraBy = "", microphoneBy = "";

    static void wake(Context c, String action, String app) {
        Intent i = new Intent(c, Guard.class).setAction(action).putExtra(APP, app);
        try { c.startForegroundService(i); } catch (IllegalStateException e) { Log.w("Straznik", "Android did not let the guard start", e); }
    }

    // After a change of settings. A sleeping guard has nothing to do and is not woken up.
    static void tell(Context c) { if (awake) wake(c, DOOR, ""); }

    @Override public void onCreate() {
        super.onCreate();
        store = Store.of(this); main = new Handler(getMainLooper()); thread = new HandlerThread("look"); thread.start(); back = new Handler(thread.getLooper());
        channels(this);
        IntentFilter apps = new IntentFilter(Intent.ACTION_PACKAGE_ADDED); apps.addAction(Intent.ACTION_PACKAGE_REMOVED); apps.addDataScheme("package");
        IntentFilter rest = new IntentFilter(Intent.ACTION_USER_PRESENT); rest.addAction(Intent.ACTION_SCREEN_ON); rest.addAction(Intent.ACTION_SCREEN_OFF);
        registerReceiver(receiver, apps); registerReceiver(receiver, rest);
        for (String s : new String[] { Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES, "enabled_notification_listeners" }) getContentResolver().registerContentObserver(Settings.Secure.getUriFor(s), false, settings);
        for (String s : new String[] { Settings.Global.ADB_ENABLED, "adb_wifi_enabled" }) getContentResolver().registerContentObserver(Settings.Global.getUriFor(s), false, settings);
        getSystemService(CameraManager.class).registerAvailabilityCallback(camera, main);
        getSystemService(AudioManager.class).registerAudioRecordingCallback(microphone, main);
        awake = true;
        back.post(this::door);          // first the door: reading all apps takes a long time right after the start of the phone
        back.post(every);
    }

    @Override public int onStartCommand(Intent i, int flags, int id) {
        String what = i == null || i.getAction() == null ? "" : i.getAction(), app = i == null || i.getStringExtra(APP) == null ? "" : i.getStringExtra(APP);
        show();
        if (what.equals(STOP)) { stopForeground(STOP_FOREGROUND_REMOVE); stopSelf(); return START_NOT_STICKY; }
        if (!app.isEmpty()) {
            getSystemService(NotificationManager.class).cancel(app, ME);
            if (what.equals(LET)) { store.let(app); store.seen(app); store.add(Kind.LET, app, Phone.name(this, app), "", false); }
            if (what.equals(CUT)) { store.cut(app, false); store.seen(app); store.add(Kind.CUT, app, Phone.name(this, app), "", false); }
            if (what.equals(KEEP)) { store.decided(app); store.seen(app); }
        }
        if (what.equals(SEEN)) { getSystemService(NotificationManager.class).cancel(app, ME); store.seen(app); }
        back.post(this::door);
        return START_STICKY;
    }

    @Override public void onDestroy() {
        awake = false;
        unregisterReceiver(receiver); getContentResolver().unregisterContentObserver(settings);
        getSystemService(CameraManager.class).unregisterAvailabilityCallback(camera); getSystemService(AudioManager.class).unregisterAudioRecordingCallback(microphone);
        main.removeCallbacksAndMessages(null); back.removeCallbacksAndMessages(null); back.post(() -> { open(); thread.quitSafely(); });
        super.onDestroy();
    }

    // Another VPN took over. Straznik does not fight for the place, it says so.
    @Override public void onRevoke() { lost(Kind.VPN_LOST); }
    private void lost(Kind how) {
        store.turn("net", false); back.post(this::open);
        alarm(store.add(how, "", "", "", !store.cut().isEmpty()));
    }

    // ---- looking at the phone ----
    private final BroadcastReceiver receiver = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent i) {
            if (Intent.ACTION_SCREEN_OFF.equals(i.getAction())) { main.removeCallbacks(cameraDark); main.postDelayed(cameraDark, LONG); return; }
            boolean gone = Intent.ACTION_PACKAGE_REMOVED.equals(i.getAction());
            if (!(gone && i.getBooleanExtra(Intent.EXTRA_REPLACING, false))) soon(gone ? 400 : 0);      // an update removes the old version for a moment
        }
    };
    private final ContentObserver settings = new ContentObserver(null) { @Override public void onChange(boolean self) { soon(0); } };
    private final Runnable every = new Runnable() { @Override public void run() { look(); back.removeCallbacks(this); back.postDelayed(this, EVERY); } };
    private final Runnable once = this::look;
    private void soon(long wait) { if (!awake) return; back.removeCallbacks(once); back.postDelayed(once, wait); }

    private void look() {
        Map<String, App> now, before = store.known();
        try { now = Phone.apps(this); } catch (RuntimeException e) { Log.w("Straznik", "could not read the apps", e); soon(60000); return; }
        if (before != null) for (Change c : Rules.changes(before, now)) tell(c);
        store.known(now);
        if (wentOn(Settings.Global.ADB_ENABLED, "debugging")) alarm(store.add(Kind.DEBUGGING, "", "", "", true));
        if (wentOn("adb_wifi_enabled", "wifiDebugging")) alarm(store.add(Kind.WIFI_DEBUGGING, "", "", "", true));
        for (String id : store.cut()) if (!now.containsKey(id)) store.let(id);
        door();
    }

    private boolean wentOn(String setting, String memory) {
        boolean is = Phone.on(this, setting), first = !store.flag(memory + "Known", false), was = store.flag(memory, false);
        if (first) store.turn(memory + "Known", true);
        if (is != was) store.turn(memory, is);
        return is && !was && !first;
    }

    private void tell(Change c) {
        App a = c.app; boolean net = store.flag("net", false), outside = a.origin.outside();
        switch (c.what) {
            case NEW:
                boolean hold = outside && net && store.holdsNew();
                if (hold) store.cut(a.id, true);
                Store.Event n = store.add(Kind.NEW, a.id, a.name, a.origin.name() + (hold ? " held" : ""), false);
                if (hold) { door(); ask(a); } else if (outside) alarm(n);
                break;
            case GAINED:
                // Reading the screen is how most banking trojans work, so such an app first loses the internet and then the question is asked.
                boolean cut = c.alarm && c.power == Power.SCREEN && outside && net && !store.cut().contains(a.id);
                if (cut) { store.cut(a.id, true); door(); }
                Store.Event g = store.add(Kind.GAINED, a.id, a.name, c.power.name(), c.alarm);
                if (c.alarm) { store.fine(a.id, false); alarm(g); }
                break;
            case WANTS_MORE: store.add(Kind.WANTS_MORE, a.id, a.name, c.power.name(), false); break;
            case GONE:
                getSystemService(NotificationManager.class).cancel(a.id, ME); store.seen(a.id); store.add(Kind.GONE, a.id, a.name, "", false); break;
        }
    }

    // ---- camera and microphone: Android says that they are used, but not by whom ----
    private final CameraManager.AvailabilityCallback camera = new CameraManager.AvailabilityCallback() {
        @Override public void onCameraUnavailable(String id) {
            if (cameras.add(id) && cameras.size() == 1) { cameraSince = SystemClock.elapsedRealtime(); main.postDelayed(whoCamera, SHORT); main.postDelayed(cameraDark, LONG); }
        }
        @Override public void onCameraAvailable(String id) {
            if (!cameras.remove(id) || !cameras.isEmpty()) return;
            main.removeCallbacks(whoCamera); main.removeCallbacks(cameraDark);
            long used = SystemClock.elapsedRealtime() - cameraSince;
            if (used >= SHORT) store.add(Kind.CAMERA, cameraBy, cameraBy.isEmpty() ? "" : Phone.name(Guard.this, cameraBy), String.valueOf(used / 1000), false);
            cameraBy = "";
        }
    };
    private final Runnable whoCamera = () -> cameraBy = Phone.onScreen(this);
    // A locked phone alone means nothing: people take photos from the lock screen and unlock with their face. A dark screen does.
    private final Runnable cameraDark = () -> { if (!cameras.isEmpty() && dark()) alarm(store.add(Kind.CAMERA_DARK, "", "", "", true)); };

    private final AudioManager.AudioRecordingCallback microphone = new AudioManager.AudioRecordingCallback() {
        @Override public void onRecordingConfigChanged(List<AudioRecordingConfiguration> all) {
            boolean used = false;
            for (AudioRecordingConfiguration r : all) if (r.getClientAudioSource() != MediaRecorder.AudioSource.REMOTE_SUBMIX && !(Build.VERSION.SDK_INT >= 29 && r.isClientSilenced())) used = true;
            long now = SystemClock.elapsedRealtime();
            if (used && microphoneSince == 0) { microphoneSince = now; main.postDelayed(whoMicrophone, 500); }
            if (used || microphoneSince == 0) return;
            long took = now - microphoneSince; microphoneSince = 0; main.removeCallbacks(whoMicrophone);
            if (took >= SHORT) store.add(Kind.MICROPHONE, microphoneBy, microphoneBy.isEmpty() ? "" : Phone.name(Guard.this, microphoneBy), String.valueOf(took / 1000), false);
            microphoneBy = "";
        }
    };
    private final Runnable whoMicrophone = () -> microphoneBy = Phone.onScreen(this);

    private boolean dark() { return !getSystemService(PowerManager.class).isInteractive(); }

    // ---- the door to the internet ----
    private synchronized void door() {
        Set<String> cut = store.cut();
        if (!awake || !store.flag("net", false) || cut.isEmpty()) { open(); show(); return; }
        if (door != null && cut.equals(behind)) return;
        // prepare() would throw out the VPN of somebody else without a word.
        boolean other = door == null && otherVpn(), may = !other && allowed();
        ParcelFileDescriptor next = may ? close(cut, true) : null;
        if (next == null && may) next = close(cut, false);           // a phone without IPv6
        if (next == null) {
            // Right after the start of the phone Android may refuse, because it is not ready. And right after Straznik was restarted
            // its own old door may still look like the VPN of somebody else. So one refusal is not the end.
            Log.w("Straznik", "the door did not close, try " + ++refused + (other ? ", another VPN" : may ? ", refused" : ", not allowed"));
            back.removeCallbacks(again);
            if (refused < 5) { back.postDelayed(again, 2000); show(); } else { refused = 0; lost(other ? Kind.VPN_LOST : Kind.VPN_TAKEN_BACK); }
            return;
        }
        refused = 0; ParcelFileDescriptor old = door; door = next; behind = cut; closed = true; shut(old); show(); store.tell();
        Log.i("Straznik", "the door is closed");
    }

    private int refused; private final Runnable again = this::door;
    private boolean allowed() { try { return prepare(this) == null; } catch (RuntimeException e) { Log.w("Straznik", "no answer about the VPN", e); return false; } }

    private ParcelFileDescriptor close(Set<String> cut, boolean six) {
        try {
            // The address of the name server lies behind the door too, or an app could send data hidden in questions about names.
            Builder b = new Builder().setSession(getString(R.string.door)).addAddress("10.77.77.1", 32).addRoute("0.0.0.0", 0).addDnsServer("10.77.77.2").setConfigureIntent(open(this, ""));
            if (six) b.addAddress("fd77:77::1", 128).addRoute("::", 0);
            int n = 0;
            for (String id : cut) try { b.addAllowedApplication(id); n++; } catch (PackageManager.NameNotFoundException e) { /* removed a moment ago */ }
            return n == 0 ? null : b.establish();             // without a name every app would be cut off
        } catch (IllegalArgumentException | IllegalStateException | SecurityException e) { Log.w("Straznik", "the door does not close", e); return null; }
    }

    private synchronized void open() { ParcelFileDescriptor old = door; door = null; behind = new HashSet<>(); closed = false; shut(old); }
    private static void shut(ParcelFileDescriptor d) { if (d != null) try { d.close(); } catch (IOException e) { /* closed already */ } }

    private boolean otherVpn() { return otherVpn(this); }
    static boolean otherVpn(Context c) {
        if (closed) return false;
        ConnectivityManager m = c.getSystemService(ConnectivityManager.class);
        try {
            for (Network n : m.getAllNetworks()) { NetworkCapabilities k = m.getNetworkCapabilities(n); if (k != null && k.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) return true; }
            return false;
        } catch (SecurityException e) {
            // A mistake in Android 11: sometimes it takes an app for a part of the system and refuses to answer, as long as the app runs. The older question still works.
            Log.w("Straznik", "asking about the VPN in the old way");
            NetworkInfo i = m.getNetworkInfo(ConnectivityManager.TYPE_VPN); return i != null && i.isConnected();
        }
    }

    // ---- notifications ----
    static void channels(Context c) {
        NotificationManager m = c.getSystemService(NotificationManager.class);
        NotificationChannel quiet = new NotificationChannel("guard", c.getString(R.string.channel_guard), NotificationManager.IMPORTANCE_LOW); quiet.setShowBadge(false);
        m.createNotificationChannel(quiet); m.createNotificationChannel(new NotificationChannel("alarm", c.getString(R.string.channel_alarm), NotificationManager.IMPORTANCE_HIGH));
    }

    static PendingIntent open(Context c, String app) {
        Intent i = new Intent(c, MainActivity.class).setAction("open:" + app).putExtra(APP, app).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        return PendingIntent.getActivity(c, app.hashCode(), i, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
    }

    private Notification.Action button(int text, String action, String app) {
        Intent i = new Intent(this, Guard.class).setAction(action).putExtra(APP, app);
        return new Notification.Action.Builder(null, getString(text), PendingIntent.getForegroundService(this, (action + app).hashCode(), i, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT)).build();
    }

    private void show() {
        int n = closed ? store.cut().size() : 0;
        Notification one = new Notification.Builder(this, "guard").setSmallIcon(R.drawable.ic_guard).setContentTitle(getString(R.string.on_guard)).setContentIntent(open(this, "")).setOngoing(true).setShowWhen(false)
            .setContentText(n == 0 ? getString(R.string.guard_quiet) : getResources().getQuantityString(R.plurals.without_internet, n, n)).build();
        if (Build.VERSION.SDK_INT >= 34) startForeground(ME, one, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE); else startForeground(ME, one);
    }

    private void post(String app, String title, String text, Notification.Action... buttons) {
        Notification.Builder b = new Notification.Builder(this, "alarm").setSmallIcon(R.drawable.ic_guard).setColor(getColor(R.color.bad)).setContentTitle(title).setContentText(text).setStyle(new Notification.BigTextStyle().bigText(text)).setContentIntent(open(this, app)).setAutoCancel(true);
        for (Notification.Action a : buttons) b.addAction(a);
        getSystemService(NotificationManager.class).notify(app, ME, b.build());
    }

    private void ask(App a) {
        post(a.id, getString(R.string.ask_title, a.name), getString(a.origin == Rules.Origin.FILE ? R.string.ask_file : R.string.ask_computer), button(R.string.let, LET, a.id), button(R.string.keep, KEEP, a.id));
    }

    private void alarm(Store.Event e) {
        boolean waits = !e.app.isEmpty() && store.waiting().contains(e.app);
        String text = Words.text(this, e);
        if (waits) post(e.app, Words.title(this, e), text + " " + getString(R.string.cut_first), button(R.string.let, LET, e.app), button(R.string.keep, KEEP, e.app));
        else post(e.app, Words.title(this, e), text, button(R.string.fine, SEEN, e.app));
    }
}
