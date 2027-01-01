package io.github.grypa_jj.straznik;

import java.util.ArrayList;
import java.util.Collection;
import java.util.EnumSet;
import java.util.List;
import java.util.Map;

// What Straznik thinks about an app. No Android in this file, so that it can be tested without a phone.
final class Rules {
    private Rules() { }

    // What an app can have. The first ones are given on special screens of Android and let an app do more than any ordinary permission.
    enum Power {
        SCREEN, NOTIFICATIONS, ADMIN, OVERLAY, INSTALL, ALL_FILES, USAGE, SMS, CALLS,
        CAMERA, MICROPHONE, LOCATION, CONTACTS, CALENDAR, PHOTOS, PHONE, BODY;
        boolean special() { return ordinal() <= USAGE.ordinal(); }
    }

    // SYSTEM: came with the phone. STORE: from an app store. FILE: from a file, a browser or a messenger. COMPUTER: over a cable or wireless debugging, or nobody knows.
    enum Origin { SYSTEM, STORE, FILE, COMPUTER; boolean outside() { return this == FILE || this == COMPUTER; } }

    enum Tone { QUIET, GOOD, DOUBT, BAD }

    enum Reason { OUTSIDE, PRETENDS, SCREEN, NOTIFICATIONS, ADMIN, SMS, OVERLAY, INSTALL, WANTS_SCREEN, HIDDEN, TEST_KEY, OLD }

    static final class App {
        String id = "", name = "", from = "", twin = "";          // twin: the built-in app whose name this one uses
        Origin origin = Origin.STORE;
        final EnumSet<Power> has = EnumSet.noneOf(Power.class), wants = EnumSet.noneOf(Power.class);   // given to it; only asked for
        boolean icon = true, testKey, enabled = true;
        int uid, target = 35;
        long installed, updated;

        boolean builtIn() { return origin == Origin.SYSTEM; }
    }

    static final class Verdict {
        int points;
        Tone tone = Tone.QUIET;
        final List<Reason> reasons = new ArrayList<Reason>();
        private void add(Reason r, int p) { reasons.add(r); points += p; }
    }

    static final int DOUBT = 30, BAD = 70;

    // Banking trojans look alike: they come from outside a store, they want to read the screen and take the codes from text messages
    // or notifications, and many hide their icon. None of these is proof. Together they are rare in honest apps.
    static Verdict judge(App a) {
        Verdict v = new Verdict();
        if (a.builtIn()) return v;
        boolean out = a.origin.outside();
        if (out) v.add(Reason.OUTSIDE, 20);
        if (a.twin.length() > 0) v.add(Reason.PRETENDS, out ? 50 : 30);
        if (a.has.contains(Power.SCREEN)) v.add(Reason.SCREEN, out ? 50 : 20);
        else if (a.wants.contains(Power.SCREEN) && out) v.add(Reason.WANTS_SCREEN, 15);
        if (a.has.contains(Power.NOTIFICATIONS)) v.add(Reason.NOTIFICATIONS, out ? 20 : 10);
        if (a.has.contains(Power.ADMIN)) v.add(Reason.ADMIN, out ? 25 : 10);
        if (a.has.contains(Power.SMS)) v.add(Reason.SMS, out ? 25 : 10);
        if (a.has.contains(Power.OVERLAY)) v.add(Reason.OVERLAY, out ? 10 : 5);
        if (a.has.contains(Power.INSTALL)) v.add(Reason.INSTALL, out ? 10 : 5);
        if (!a.icon) v.add(Reason.HIDDEN, out ? 20 : 5);
        if (a.testKey) v.add(Reason.TEST_KEY, 10);
        if (a.target < 23) v.add(Reason.OLD, 15);      // such an app got every permission at once, without a question
        v.tone = v.points >= BAD ? Tone.BAD : v.points >= DOUBT ? Tone.DOUBT : Tone.QUIET;
        return v;
    }

    enum What { NEW, GAINED, WANTS_MORE, GONE }

    static final class Change {
        final What what; final App app; final Power power; final boolean alarm;
        Change(What what, App app, Power power, boolean alarm) { this.what = what; this.app = app; this.power = power; this.alarm = alarm; }
        @Override public String toString() { return what + " " + app.id + (power == null ? "" : " " + power) + (alarm ? " !" : ""); }
    }

    // What is different between two looks at the phone. What somebody can do with the whole phone is an alarm, except for apps that came with it.
    static List<Change> changes(Map<String, App> before, Map<String, App> now) {
        List<Change> all = new ArrayList<Change>();
        for (App a : now.values()) {
            App b = before.get(a.id);
            if (b == null) all.add(new Change(What.NEW, a, null, a.origin.outside()));
            for (Power p : a.has) if (p.special() && (b == null || !b.has.contains(p))) all.add(new Change(What.GAINED, a, p, !a.builtIn() && alarming(p, a.origin)));
            if (b == null || a.builtIn()) continue;
            for (Power p : a.wants) if (p.special() && !b.wants.contains(p) && !b.has.contains(p)) all.add(new Change(What.WANTS_MORE, a, p, false));
        }
        for (App b : before.values()) if (!now.containsKey(b.id) && !b.builtIn()) all.add(new Change(What.GONE, b, null, false));
        return all;
    }

    static boolean alarming(Power p, Origin from) {
        return p == Power.SCREEN || p == Power.NOTIFICATIONS || p == Power.ADMIN || from.outside() && (p == Power.OVERLAY || p == Power.INSTALL);
    }

    // A name that only looks the same: other case, spaces, or letters borrowed from another alphabet.
    static String plain(String name) {
        StringBuilder b = new StringBuilder();
        String lower = name.toLowerCase(java.util.Locale.ROOT), from = "аеорсухікмтвнɡӏ0", to = "aeopcyxikmtbhglo";
        for (int i = 0; i < lower.length(); i++) {
            char c = lower.charAt(i); int k = from.indexOf(c);
            if (k >= 0) c = to.charAt(k);
            if (Character.isLetterOrDigit(c)) b.append(c);
        }
        return b.toString();
    }

    // Finds apps that use the name of an app that came with the phone.
    static void twins(Collection<App> apps) {
        java.util.HashMap<String, App> own = new java.util.HashMap<String, App>();
        for (App a : apps) if (a.builtIn() && a.icon && plain(a.name).length() > 2) own.put(plain(a.name), a);
        for (App a : apps) { App o = a.builtIn() ? null : own.get(plain(a.name)); a.twin = o == null ? "" : o.name; }
    }

    // Months since the phone got its last security update ("2026-11-05").
    static int age(String patch, int year, int month) {
        try { return Math.max(0, (year - Integer.parseInt(patch.substring(0, 4))) * 12 + month - Integer.parseInt(patch.substring(5, 7))); }
        catch (RuntimeException e) { return -1; }
    }
}
