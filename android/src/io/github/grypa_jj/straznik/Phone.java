package io.github.grypa_jj.straznik;

import android.app.AppOpsManager;
import android.app.KeyguardManager;
import android.app.admin.DevicePolicyManager;
import android.app.usage.NetworkStats;
import android.app.usage.NetworkStatsManager;
import android.app.usage.UsageEvents;
import android.app.usage.UsageStatsManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.InstallSourceInfo;
import android.content.pm.PackageInfo;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.content.pm.ServiceInfo;
import android.content.pm.Signature;
import android.net.ConnectivityManager;
import android.os.Build;
import android.provider.Settings;

import java.io.ByteArrayInputStream;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

import io.github.grypa_jj.straznik.Rules.App;
import io.github.grypa_jj.straznik.Rules.Origin;
import io.github.grypa_jj.straznik.Rules.Power;

// Reads facts from Android: which apps there are, where they came from and what they may do.
final class Phone {
    private Phone() { }

    private static final Set<String> STORES = new HashSet<>(Arrays.asList("com.android.vending", "com.sec.android.app.samsungapps", "com.huawei.appmarket", "com.hihonor.appmarket", "com.xiaomi.mipicks",
        "com.amazon.venezia", "com.heytap.market", "com.oppo.market", "com.vivo.appstore", "org.fdroid.fdroid", "org.fdroid.basic", "com.aurora.store", "com.looker.droidify"));

    private static final Map<String, Power> PERMISSIONS = new HashMap<>();
    private static void all(Power p, String... names) { for (String n : names) PERMISSIONS.put("android.permission." + n, p); }
    static {
        all(Power.SMS, "READ_SMS", "RECEIVE_SMS", "SEND_SMS", "RECEIVE_MMS", "RECEIVE_WAP_PUSH");
        all(Power.CALLS, "READ_CALL_LOG", "WRITE_CALL_LOG", "CALL_PHONE", "ANSWER_PHONE_CALLS", "PROCESS_OUTGOING_CALLS");
        all(Power.CAMERA, "CAMERA"); all(Power.MICROPHONE, "RECORD_AUDIO"); all(Power.LOCATION, "ACCESS_FINE_LOCATION", "ACCESS_COARSE_LOCATION");
        all(Power.CONTACTS, "READ_CONTACTS", "WRITE_CONTACTS", "GET_ACCOUNTS"); all(Power.CALENDAR, "READ_CALENDAR", "WRITE_CALENDAR");
        all(Power.PHOTOS, "READ_MEDIA_IMAGES", "READ_MEDIA_VIDEO", "READ_MEDIA_AUDIO", "READ_EXTERNAL_STORAGE", "WRITE_EXTERNAL_STORAGE");
        all(Power.PHONE, "READ_PHONE_STATE", "READ_PHONE_NUMBERS"); all(Power.BODY, "BODY_SENSORS", "ACTIVITY_RECOGNITION");
    }

    // Permissions that are given on a screen of their own. The system keeps the answer in another place.
    private static final Object[][] SPECIAL = {
        { "android.permission.SYSTEM_ALERT_WINDOW", AppOpsManager.OPSTR_SYSTEM_ALERT_WINDOW, Power.OVERLAY },
        { "android.permission.REQUEST_INSTALL_PACKAGES", "android:request_install_packages", Power.INSTALL },
        { "android.permission.MANAGE_EXTERNAL_STORAGE", "android:manage_external_storage", Power.ALL_FILES },
        { "android.permission.PACKAGE_USAGE_STATS", AppOpsManager.OPSTR_GET_USAGE_STATS, Power.USAGE } };

    @SuppressWarnings("deprecation")
    static Map<String, App> apps(Context c) {
        PackageManager pm = c.getPackageManager();
        Set<String> readers = named(c, Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES), listeners = named(c, "enabled_notification_listeners"), admins = new HashSet<>(), icons = new HashSet<>();
        List<ComponentName> active = c.getSystemService(DevicePolicyManager.class).getActiveAdmins();
        if (active != null) for (ComponentName n : active) admins.add(n.getPackageName());
        for (ResolveInfo r : pm.queryIntentActivities(new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0)) icons.add(r.activityInfo.packageName);

        Map<String, App> found = new LinkedHashMap<>();
        for (PackageInfo p : pm.getInstalledPackages(PackageManager.GET_PERMISSIONS | PackageManager.GET_SERVICES)) {
            ApplicationInfo i = p.applicationInfo;
            if (i == null || p.packageName.equals(c.getPackageName())) continue;
            if ((i.flags & (ApplicationInfo.FLAG_SYSTEM | ApplicationInfo.FLAG_HAS_CODE)) == ApplicationInfo.FLAG_SYSTEM) continue;      // only colors and pictures of the phone, no program
            App a = new App();
            a.id = p.packageName; a.name = String.valueOf(i.loadLabel(pm)).trim(); a.uid = i.uid; a.target = i.targetSdkVersion; a.enabled = i.enabled;
            a.installed = p.firstInstallTime; a.updated = p.lastUpdateTime; a.icon = icons.contains(a.id);
            origin(pm, i, a);
            a.testKey = a.origin.outside() && testKey(pm, a.id);

            List<String> asked = p.requestedPermissions == null ? Arrays.<String>asList() : Arrays.asList(p.requestedPermissions);
            for (int k = 0; k < asked.size(); k++) {
                Power w = PERMISSIONS.get(asked.get(k));
                if (w != null) ((p.requestedPermissionsFlags[k] & PackageInfo.REQUESTED_PERMISSION_GRANTED) != 0 ? a.has : a.wants).add(w);
            }
            for (Object[] s : SPECIAL) if (asked.contains(s[0])) (allowed(c, (String) s[1], a.uid, a.id) ? a.has : a.wants).add((Power) s[2]);
            if (p.services != null) for (ServiceInfo s : p.services) {
                if ("android.permission.BIND_ACCESSIBILITY_SERVICE".equals(s.permission)) a.wants.add(Power.SCREEN);
                if ("android.permission.BIND_NOTIFICATION_LISTENER_SERVICE".equals(s.permission)) a.wants.add(Power.NOTIFICATIONS);
            }
            if (readers.contains(a.id)) a.has.add(Power.SCREEN);
            if (listeners.contains(a.id)) a.has.add(Power.NOTIFICATIONS);
            if (admins.contains(a.id)) a.has.add(Power.ADMIN);
            a.wants.removeAll(a.has);
            found.put(a.id, a);
        }
        Rules.twins(found.values());
        return found;
    }

    // "app/service:app/service" -> the apps
    private static Set<String> named(Context c, String setting) {
        Set<String> s = new HashSet<>(); String v;
        try { v = Settings.Secure.getString(c.getContentResolver(), setting); } catch (SecurityException e) { v = null; }
        if (v != null) for (String one : v.split(":")) { int k = one.indexOf('/'); if (k > 0) s.add(one.substring(0, k)); }
        return s;
    }

    @SuppressWarnings("deprecation")
    static boolean allowed(Context c, String op, int uid, String id) {
        try { return c.getSystemService(AppOpsManager.class).checkOpNoThrow(op, uid, id) == AppOpsManager.MODE_ALLOWED; }
        catch (IllegalArgumentException | SecurityException e) { return false; }        // an older Android that does not know this one
    }

    @SuppressWarnings("deprecation")
    private static void origin(PackageManager pm, ApplicationInfo i, App a) {
        if ((i.flags & ApplicationInfo.FLAG_SYSTEM) != 0) { a.origin = Origin.SYSTEM; return; }
        String by = null; boolean file = false;
        try {
            if (Build.VERSION.SDK_INT >= 30) {
                InstallSourceInfo s = pm.getInstallSourceInfo(i.packageName); by = s.getInstallingPackageName();
                if (Build.VERSION.SDK_INT >= 33) file = s.getPackageSource() == PackageInstaller.PACKAGE_SOURCE_LOCAL_FILE || s.getPackageSource() == PackageInstaller.PACKAGE_SOURCE_DOWNLOADED_FILE;
            } else by = pm.getInstallerPackageName(i.packageName);
        } catch (PackageManager.NameNotFoundException | IllegalArgumentException e) { by = null; }
        if (by == null || by.equals("com.android.shell")) { a.origin = file ? Origin.FILE : Origin.COMPUTER; return; }
        boolean builtIn = false;
        try { ApplicationInfo b = pm.getApplicationInfo(by, 0); a.from = String.valueOf(b.loadLabel(pm)); builtIn = (b.flags & ApplicationInfo.FLAG_SYSTEM) != 0; }
        catch (PackageManager.NameNotFoundException e) { a.from = by; }
        // An installer that came with the phone and is not the window "Install this app?" is the store or the updater of its maker.
        boolean window = by.contains("packageinstaller");
        a.origin = !file && (STORES.contains(by) || builtIn && !window) ? Origin.STORE : Origin.FILE;
        if (window) a.from = "";
    }

    // Apps meant for people are not signed with the test key that every developer tool creates.
    @SuppressWarnings("deprecation")
    private static boolean testKey(PackageManager pm, String id) {
        try {
            Signature[] s = Build.VERSION.SDK_INT >= 28 ? pm.getPackageInfo(id, PackageManager.GET_SIGNING_CERTIFICATES).signingInfo.getApkContentsSigners() : pm.getPackageInfo(id, PackageManager.GET_SIGNATURES).signatures;
            X509Certificate x = (X509Certificate) CertificateFactory.getInstance("X.509").generateCertificate(new ByteArrayInputStream(s[0].toByteArray()));
            return x.getSubjectX500Principal().getName().contains("CN=Android Debug");
        } catch (Exception e) { return false; }
    }

    static boolean mayAskUsage(Context c) { return allowed(c, AppOpsManager.OPSTR_GET_USAGE_STATS, android.os.Process.myUid(), c.getPackageName()); }

    // Bytes sent in the last seven days. -1: unknown, because Android was not told to let Straznik see it.
    static long sent(Context c, int uid) {
        if (!mayAskUsage(c)) return -1;
        long sum = 0, now = System.currentTimeMillis(); NetworkStatsManager m = c.getSystemService(NetworkStatsManager.class);
        for (int type : new int[] { ConnectivityManager.TYPE_WIFI, ConnectivityManager.TYPE_MOBILE }) {
            NetworkStats s = null;
            try {
                s = m.queryDetailsForUid(type, null, now - 7 * 86400000L, now, uid); NetworkStats.Bucket b = new NetworkStats.Bucket();
                while (s.hasNextBucket()) { s.getNextBucket(b); sum += b.getTxBytes(); }
            } catch (SecurityException | IllegalArgumentException | NullPointerException e) { if (type == ConnectivityManager.TYPE_WIFI) return -1; }
            finally { if (s != null) s.close(); }
        }
        return sum;
    }

    // The app that is on the screen. Android does not say who uses the camera, so this is a guess. "": unknown.
    static String onScreen(Context c) {
        if (!mayAskUsage(c)) return "";
        long now = System.currentTimeMillis(); String last = "";
        UsageEvents e = c.getSystemService(UsageStatsManager.class).queryEvents(now - 3600000, now); UsageEvents.Event one = new UsageEvents.Event();
        while (e != null && e.getNextEvent(one)) if (one.getEventType() == UsageEvents.Event.MOVE_TO_FOREGROUND) last = one.getPackageName();
        return last.equals(c.getPackageName()) ? "" : last;
    }

    static String name(Context c, String id) {
        PackageManager pm = c.getPackageManager();
        try { return String.valueOf(pm.getApplicationInfo(id, 0).loadLabel(pm)); } catch (PackageManager.NameNotFoundException e) { return id; }
    }

    static boolean on(Context c, String setting) {
        try { return Settings.Global.getInt(c.getContentResolver(), setting, 0) == 1; } catch (SecurityException e) { return false; }
    }

    static boolean screenLock(Context c) { return c.getSystemService(KeyguardManager.class).isDeviceSecure(); }
}
