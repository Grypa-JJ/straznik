package io.github.grypa_jj.straznik;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Collection;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

import io.github.grypa_jj.straznik.Rules.App;
import io.github.grypa_jj.straznik.Rules.Origin;
import io.github.grypa_jj.straznik.Rules.Power;

// What Straznik remembers. Everything stays in its own folder on the phone, and Android is told not to copy it anywhere.
final class Store {
    private static Store one;
    static synchronized Store of(Context c) { if (one == null) one = new Store(c.getApplicationContext()); return one; }

    enum Kind { NEW, GAINED, WANTS_MORE, GONE, CUT, LET, CAMERA, MICROPHONE, CAMERA_DARK, DEBUGGING, WIFI_DEBUGGING, VPN_LOST, VPN_TAKEN_BACK, STARTED, STOPPED }

    static final class Event {
        long time; Kind kind; String app = "", name = "", extra = ""; boolean alarm, done;

        JSONObject write() throws JSONException {
            return new JSONObject().put("time", time).put("kind", kind.name()).put("app", app).put("name", name).put("extra", extra).put("alarm", alarm).put("done", done);
        }
        static Event read(JSONObject o) throws JSONException {
            Event e = new Event(); e.time = o.getLong("time"); e.kind = Kind.valueOf(o.getString("kind")); e.app = o.getString("app"); e.name = o.getString("name"); e.extra = o.getString("extra");
            e.alarm = o.getBoolean("alarm"); e.done = o.getBoolean("done"); return e;
        }
    }

    private static final int MOST = 400; private static final long DAYS = 90 * 86400000L;
    private final SharedPreferences p; private final List<Event> events = new ArrayList<>();
    Runnable changed;            // the open window wants to know

    private Store(Context c) {
        p = c.getSharedPreferences("straznik", Context.MODE_PRIVATE);
        try {
            JSONArray a = new JSONArray(p.getString("events", "[]"));
            for (int i = 0; i < a.length(); i++) try { events.add(Event.read(a.getJSONObject(i))); } catch (JSONException | IllegalArgumentException e) { /* one damaged line is no reason to lose the others */ }
        } catch (JSONException e) { /* damaged: start again */ }
    }

    boolean flag(String name, boolean otherwise) { return p.getBoolean(name, otherwise); }
    void turn(String name, boolean on) { p.edit().putBoolean(name, on).apply(); tell(); }

    boolean on() { return flag("on", false); }
    boolean holdsNew() { return flag("hold", true); }

    synchronized Set<String> set(String name) { return new HashSet<>(p.getStringSet(name, new HashSet<String>())); }
    private synchronized void put(String name, String id, boolean in) { Set<String> s = set(name); if (in ? s.add(id) : s.remove(id)) p.edit().putStringSet(name, s).apply(); }

    // cut: has no internet. waiting: has no internet until somebody decides.
    Set<String> cut() { return set("cut"); }
    Set<String> waiting() { return set("waiting"); }
    void cut(String id, boolean waits) { put("cut", id, true); put("waiting", id, waits); tell(); }
    void let(String id) { put("cut", id, false); put("waiting", id, false); tell(); }
    void fine(String id, boolean is) { put("fine", id, is); tell(); }       // somebody looked at the app and knows it
    void decided(String id) { put("waiting", id, false); tell(); }

    synchronized List<Event> events() { List<Event> l = new ArrayList<>(events); java.util.Collections.reverse(l); return l; }

    Event add(Kind k, String app, String name, String extra, boolean alarm) {
        Event e = new Event(); e.time = System.currentTimeMillis(); e.kind = k; e.app = app; e.name = name; e.extra = extra; e.alarm = alarm;
        synchronized (this) { events.add(e); save(); }
        tell(); return e;
    }

    // Somebody has seen the alarms about this app ("" for alarms about the phone).
    void seen(String app) { synchronized (this) { for (Event e : events) if (e.app.equals(app)) e.done = true; save(); } tell(); }

    // The VPN is allowed again. True if there was an alarm about it.
    boolean seenVpn() {
        boolean was = false;
        synchronized (this) { for (Event e : events) if ((e.kind == Kind.VPN_LOST || e.kind == Kind.VPN_TAKEN_BACK) && e.alarm && !e.done) { e.done = true; was = true; } if (was) save(); }
        if (was) tell(); return was;
    }

    synchronized Event alarm() { for (int i = events.size() - 1; i >= 0; i--) if (events.get(i).alarm && !events.get(i).done) return events.get(i); return null; }

    void forget() { synchronized (this) { events.clear(); save(); } tell(); }

    private void save() {
        long old = System.currentTimeMillis() - DAYS;
        while (events.size() > MOST || !events.isEmpty() && events.get(0).time < old) events.remove(0);
        JSONArray a = new JSONArray();
        try { for (Event e : events) a.put(e.write()); } catch (JSONException e) { return; }
        p.edit().putString("events", a.toString()).apply();
    }

    void tell() { Runnable r = changed; if (r != null) r.run(); }

    // What the phone looked like the last time. null: never seen.
    Map<String, App> known() {
        String s = p.getString("known", null); if (s == null) return null;
        Map<String, App> m = new HashMap<>();
        try {
            JSONArray all = new JSONArray(s);
            for (int i = 0; i < all.length(); i++) {
                JSONObject o = all.getJSONObject(i); App a = new App();
                a.id = o.getString("id"); a.name = o.getString("name"); a.origin = Origin.valueOf(o.getString("origin")); read(o.getString("has"), a.has); read(o.getString("wants"), a.wants); m.put(a.id, a);
            }
        } catch (JSONException | IllegalArgumentException e) { return null; }
        return m;
    }

    private static void read(String s, Collection<Power> to) { for (String one : s.split(",")) if (!one.isEmpty()) to.add(Power.valueOf(one)); }
    private static String write(Collection<Power> all) { StringBuilder b = new StringBuilder(); for (Power w : all) b.append(b.length() > 0 ? "," : "").append(w.name()); return b.toString(); }

    void known(Map<String, App> now) {
        JSONArray all = new JSONArray();
        try { for (App a : now.values()) all.put(new JSONObject().put("id", a.id).put("name", a.name).put("origin", a.origin.name()).put("has", write(a.has)).put("wants", write(a.wants))); }
        catch (JSONException e) { return; }
        p.edit().putString("known", all.toString()).apply();
    }
}
