package io.github.grypa_jj.straznik;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.NotificationManager;
import android.content.ActivityNotFoundException;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.content.res.Configuration;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.net.Uri;
import android.net.VpnService;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.PowerManager;
import android.provider.Settings;
import android.text.format.DateUtils;
import android.text.format.Formatter;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.widget.BaseAdapter;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.Calendar;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

import io.github.grypa_jj.straznik.Rules.App;
import io.github.grypa_jj.straznik.Rules.Power;
import io.github.grypa_jj.straznik.Rules.Reason;
import io.github.grypa_jj.straznik.Rules.Tone;
import io.github.grypa_jj.straznik.Rules.Verdict;
import io.github.grypa_jj.straznik.Store.Event;

// The whole window: On duty, Apps, Events, Phone, and the card of one app.
public final class MainActivity extends Activity {
    static final int DUTY = 0, APPS = 1, EVENTS = 2, PHONE = 3; private static final int ASK_VPN = 1, ASK_NOTES = 2;
    private static final int WORTH = -1, YOURS = -2, OFFLINE = -3, BUILT_IN = -4;       // what the list shows; from 0: apps with this power

    private Store store; private final Handler main = new Handler(); private final ExecutorService work = Executors.newSingleThreadExecutor(), pictures = Executors.newFixedThreadPool(2);
    private LinearLayout root, bar; private FrameLayout body; private View strip;
    private int tab = DUTY, filter = YOURS, top, bottom; private String card = ""; private Map<String, App> apps; private final Map<String, Drawable> icons = new HashMap<>();
    private final Map<String, Long> sent = new HashMap<>(); private final Map<String, Integer> places = new HashMap<>(); private View moving; private String shownKey = "";

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        store = Store.of(this); Guard.channels(this);
        if (saved != null) { tab = saved.getInt("tab"); filter = saved.getInt("filter"); card = saved.getString("card", ""); }
        root = column(); strip = new View(this); body = new FrameLayout(this); bar = new LinearLayout(this);
        root.setBackgroundColor(getColor(R.color.paper)); root.addView(strip, new LinearLayout.LayoutParams(-1, 0)); root.addView(body, new LinearLayout.LayoutParams(-1, 0, 1)); root.addView(line()); root.addView(bar);
        root.setOnApplyWindowInsetsListener((v, i) -> {
            top = i.getSystemWindowInsetTop(); bottom = i.getSystemWindowInsetBottom(); strip.getLayoutParams().height = top; strip.requestLayout();
            root.setPadding(i.getSystemWindowInsetLeft(), 0, i.getSystemWindowInsetRight(), bottom); return i.consumeSystemWindowInsets();
        });
        root.setSystemUiVisibility(View.SYSTEM_UI_FLAG_LAYOUT_STABLE | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION);
        setContentView(root);
        asked(getIntent());
    }

    @Override protected void onSaveInstanceState(Bundle b) { super.onSaveInstanceState(b); b.putInt("tab", tab); b.putInt("filter", filter); b.putString("card", card); }
    @Override protected void onNewIntent(Intent i) { super.onNewIntent(i); asked(i); }
    private void asked(Intent i) { String app = i.getStringExtra(Guard.APP); if (app != null) { card = app; tab = app.isEmpty() ? DUTY : APPS; i.removeExtra(Guard.APP); } }

    @Override protected void onResume() {
        super.onResume();
        store.changed = () -> main.post(this::refresh);
        if (store.on() && !Guard.awake) Guard.wake(this, "", "");
        draw(); refresh();
    }
    @Override protected void onPause() { store.changed = null; super.onPause(); }
    @Override protected void onDestroy() { main.removeCallbacksAndMessages(null); work.shutdown(); pictures.shutdown(); super.onDestroy(); }

    @Override public void onBackPressed() {
        if (!card.isEmpty()) card = ""; else if (tab != DUTY) tab = DUTY; else { super.onBackPressed(); return; }
        draw();
    }

    private final Runnable read = () -> work.execute(() -> {
        Map<String, App> now = Phone.apps(this);
        main.post(() -> { if (isDestroyed()) return; apps = now; sent.clear(); settle(); draw(); });
    });
    private void refresh() { if (isDestroyed()) return; main.removeCallbacks(read); main.postDelayed(read, 60); }

    // An alarm about something that is over is not an alarm any more.
    private void settle() {
        Event e = store.alarm();
        if (e == null || e.app.isEmpty() || e.kind != Store.Kind.GAINED) return;
        App a = apps.get(e.app); if (a == null || !a.has.contains(Power.valueOf(e.extra))) store.seen(e.app);
    }

    // ---- pages ----
    private void draw() {
        if (moving != null) places.put(shownKey, moving instanceof ListView ? ((ListView) moving).getFirstVisiblePosition() : moving.getScrollY());
        moving = null; body.removeAllViews(); shownKey = tab + "|" + filter + "|" + card;
        boolean duty = tab == DUTY && card.isEmpty(); int color = getColor(R.color.paper);
        View v = !card.isEmpty() ? card() : duty ? duty() : tab == APPS ? list() : tab == EVENTS ? events() : phone();
        body.addView(v, new FrameLayout.LayoutParams(-1, -1));
        if (duty) color = scene();
        strip.setBackgroundColor(color); bars(duty || !night());
        bar.removeAllViews();
        int[] names = { R.string.tab_duty, R.string.tab_apps, R.string.tab_events, R.string.tab_phone }, icons = { R.drawable.ic_duty, R.drawable.ic_apps, R.drawable.ic_events, R.drawable.ic_phone };
        for (int i = 0; i < names.length; i++) {
            final int n = i; boolean here = tab == i; LinearLayout b = column(); b.setGravity(Gravity.CENTER); b.setMinimumHeight(dp(56)); b.setPadding(0, dp(6), 0, dp(6)); b.setBackground(touch());
            ImageView p = new ImageView(this); p.setImageResource(icons[i]); p.setImageTintList(ColorStateList.valueOf(getColor(here ? R.color.ink : R.color.sub))); b.addView(p, new LinearLayout.LayoutParams(dp(24), dp(24)));
            TextView t = text(getString(names[i]), 12, here, here ? R.color.ink : R.color.sub); t.setGravity(Gravity.CENTER); t.setSingleLine(true); b.addView(t);
            b.setOnClickListener(x -> { tab = n; card = ""; places.remove(n + "|" + filter + "|"); draw(); }); b.setSelected(here); b.setContentDescription(getString(names[i])); bar.addView(b, new LinearLayout.LayoutParams(0, -2, 1));
        }
        Integer place = places.get(shownKey);
        if (moving != null && place != null) { View m = moving; int y = place; if (m instanceof ListView) ((ListView) m).setSelection(y); else m.post(() -> m.scrollTo(0, y)); }
    }

    private Cat.Mood mood() {
        if (!store.on()) return Cat.Mood.OFF;
        if (store.alarm() != null) return Cat.Mood.ALARM;
        return store.waiting().isEmpty() ? Cat.Mood.CALM : Cat.Mood.ASK;
    }
    private int scene() { Cat.Mood m = mood(); return getColor(m == Cat.Mood.OFF ? R.color.scene_off : m == Cat.Mood.CALM ? R.color.scene_calm : m == Cat.Mood.ASK ? R.color.scene_ask : R.color.scene_alarm); }

    private View duty() {
        LinearLayout page = column(), s = column(), rest = inner();
        Cat.Mood m = mood(); Event alarm = store.alarm(); Set<String> cut = store.cut(), waiting = store.waiting(); boolean net = store.flag("net", false);
        s.setBackgroundColor(scene()); side(s, 20); s.setPadding(s.getPaddingLeft(), dp(12), s.getPaddingRight(), dp(20));
        String head, say = "", held = ""; LinearLayout choices = new Flow(this);
        if (m == Cat.Mood.OFF) {
            head = getString(R.string.s_off); say = getString(R.string.s_off_text); choices.addView(button(R.string.start, true, v -> start()));
        } else if (m == Cat.Mood.ALARM) {
            final String id = alarm.app; head = Words.title(this, alarm); say = Words.text(this, alarm); held = alarm.name;
            if (waiting.contains(id)) { say += " " + getString(R.string.cut_first); choices.addView(button(R.string.keep, true, v -> Guard.wake(this, Guard.KEEP, id))); choices.addView(button(R.string.let, false, v -> Guard.wake(this, Guard.LET, id))); }
            else {
                boolean vpn = alarm.kind == Store.Kind.VPN_LOST || alarm.kind == Store.Kind.VPN_TAKEN_BACK;
                if (vpn && !net) choices.addView(button(R.string.net_on, true, v -> net()));
                choices.addView(button(vpn ? R.string.understood : R.string.fine, id.isEmpty() && !(vpn && !net), v -> Guard.wake(this, Guard.SEEN, id)));
            }
            if (!id.isEmpty()) choices.addView(button(R.string.show, !waiting.contains(id), v -> open(id)));
            else if (alarm.kind == Store.Kind.DEBUGGING || alarm.kind == Store.Kind.WIFI_DEBUGGING) choices.addView(button(R.string.settings, false, v -> go(new Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS))));
        } else if (m == Cat.Mood.ASK) {
            final String id = waiting.iterator().next(); held = name(id); App a = apps == null ? null : apps.get(id);
            head = getString(R.string.ask_title, held); say = getString(a != null && a.origin == Rules.Origin.FILE ? R.string.ask_file : R.string.ask_computer);
            choices.addView(button(R.string.keep, true, v -> Guard.wake(this, Guard.KEEP, id))); choices.addView(button(R.string.let, false, v -> Guard.wake(this, Guard.LET, id))); choices.addView(button(R.string.show, false, v -> open(id)));
        } else {
            int worth = worth(); head = getString(R.string.s_calm);
            say = apps == null ? getString(R.string.reading) : worth == 0 ? getString(R.string.s_calm_text) : getResources().getQuantityString(R.plurals.s_worth, worth, worth);
            if (worth > 0) choices.addView(button(R.string.show, true, v -> { tab = APPS; filter = WORTH; draw(); }));
            if (!net) { say += " " + getString(R.string.s_net); choices.addView(button(R.string.net_on, worth == 0, v -> net())); }
        }
        boolean wide = getResources().getConfiguration().screenWidthDp >= 600;
        Cat cat = new Cat(this); cat.set(m, held); LinearLayout.LayoutParams where = new LinearLayout.LayoutParams(-2, dp(wide ? 150 : 176)); where.gravity = Gravity.CENTER_HORIZONTAL; s.addView(cat, where);
        TextView h = text(head, 26, true, R.color.on_scene); h.setPadding(0, dp(14), 0, dp(6)); if (Build.VERSION.SDK_INT >= 28) h.setAccessibilityHeading(true); s.addView(h);
        TextView t = text(say, 15, false, R.color.on_scene); t.setPadding(0, 0, 0, dp(12)); s.addView(t); s.addView(choices); page.addView(s);

        rest.addView(heading(R.string.on_guard)); boolean on = store.on();
        if (!on) rest.addView(row(Tone.QUIET, getString(R.string.g_apps), getString(R.string.g_off), null));
        else rest.addView(row(net && store.holdsNew() ? Tone.GOOD : Tone.DOUBT, getString(R.string.g_apps), getString(net && store.holdsNew() ? R.string.g_apps_held : R.string.g_apps_told), v -> page(PHONE)));
        List<String> readers = new ArrayList<>(); boolean bad = false;
        if (apps != null) for (App a : apps.values()) if (a.has.contains(Power.SCREEN) && !a.builtIn()) { readers.add(a.name); bad |= Rules.judge(a).tone == Tone.BAD; }
        rest.addView(row(bad ? Tone.BAD : readers.isEmpty() ? Tone.GOOD : Tone.DOUBT, getString(R.string.g_screen), apps == null ? getString(R.string.reading) : readers.isEmpty() ? getString(R.string.g_screen_none) : getString(R.string.g_screen_some, join(readers)), v -> { filter = Power.SCREEN.ordinal(); page(APPS); }));
        rest.addView(row(!net || !on || !cut.isEmpty() && !Guard.closed ? Tone.DOUBT : Tone.GOOD, getString(R.string.g_net), !net || !on ? getString(R.string.g_net_off) : cut.isEmpty() ? getString(R.string.g_net_none) : !Guard.closed ? getString(R.string.g_net_soon) : getResources().getQuantityString(R.plurals.without_internet, cut.size(), cut.size()), v -> { if (!net) net(); else { filter = OFFLINE; page(APPS); } }));
        rest.addView(row(on ? Tone.GOOD : Tone.QUIET, getString(R.string.g_camera), getString(on ? R.string.g_camera_on : R.string.g_off), v -> page(EVENTS)));
        Health worst = worst(); rest.addView(row(worst.tone, getString(R.string.g_phone), worst.tone == Tone.GOOD ? getString(R.string.g_phone_good) : worst.title, v -> page(PHONE)));
        rest.addView(heading(R.string.today)); int n = 0;
        for (Event e : store.events()) if (DateUtils.isToday(e.time) && n++ < 5) rest.addView(event(e));
        if (n == 0) rest.addView(note(getString(R.string.nothing)));
        page.addView(rest); return scroll(page);
    }

    private int worth() { int n = 0; if (apps != null) for (App a : apps.values()) if (Rules.judge(a).tone != Tone.QUIET && !store.set("fine").contains(a.id)) n++; return n; }

    private View list() {
        LinearLayout page = column(); page.addView(title(getString(R.string.tab_apps), false));
        HorizontalScrollView across = new HorizontalScrollView(this); across.setHorizontalScrollBarEnabled(false); LinearLayout chips = new LinearLayout(this); chips.setPadding(dp(16), 0, dp(8), dp(8)); across.addView(chips); page.addView(across);
        int[] what = { YOURS, WORTH, Power.SCREEN.ordinal(), Power.NOTIFICATIONS.ordinal(), Power.SMS.ordinal(), Power.CAMERA.ordinal(), Power.MICROPHONE.ordinal(), Power.LOCATION.ordinal(), Power.ALL_FILES.ordinal(), Power.INSTALL.ordinal(), OFFLINE, BUILT_IN };
        for (int f : what) { View c = chip(f); chips.addView(c); if (f == filter) across.post(() -> across.scrollTo(Math.max(0, c.getLeft() - dp(16)), 0)); }
        if (apps == null) { page.addView(wide(note(getString(R.string.reading)))); return page; }
        List<App> shown = new ArrayList<>(); Map<String, Verdict> verdicts = new HashMap<>(); Set<String> cut = store.cut(), fine = store.set("fine");
        for (App a : apps.values()) {
            Verdict v = Rules.judge(a); verdicts.put(a.id, v); boolean own = !a.builtIn();
            if (filter == WORTH ? v.tone != Tone.QUIET && !fine.contains(a.id) : filter == YOURS ? own : filter == OFFLINE ? cut.contains(a.id) : filter == BUILT_IN ? !own : a.has.contains(Power.values()[filter]) && (own || Power.values()[filter].special())) shown.add(a);
        }
        Collections.sort(shown, (a, b) -> { int k = verdicts.get(b.id).points - verdicts.get(a.id).points; return k != 0 && filter != BUILT_IN ? k : a.name.compareToIgnoreCase(b.name); });
        page.addView(wide(note(filter == WORTH && shown.isEmpty() ? getString(R.string.l_worth_none) : getResources().getQuantityString(R.plurals.l_apps, shown.size(), shown.size()) + (filter == WORTH ? " " + getString(R.string.l_worth) : filter == BUILT_IN ? " " + getString(R.string.l_built_in) : filter >= 0 && filter > Power.USAGE.ordinal() ? " " + getString(R.string.l_yours_only) : ""))));
        ListView l = new ListView(this); l.setDivider(null); l.setSelector(android.R.color.transparent); l.setClipToPadding(false); side(l, 4); l.setPadding(l.getPaddingLeft(), 0, l.getPaddingRight(), dp(16));
        l.setAdapter(new BaseAdapter() {
            @Override public int getCount() { return shown.size(); }
            @Override public Object getItem(int i) { return shown.get(i); }
            @Override public long getItemId(int i) { return i; }
            @Override public View getView(int i, View old, ViewGroup p) {
                App a = shown.get(i); Verdict v = verdicts.get(a.id); boolean ok = fine.contains(a.id);
                String say = cut.contains(a.id) ? getString(R.string.offline) : v.tone == Tone.QUIET || ok ? Words.origin(MainActivity.this, a) : Words.reason(MainActivity.this, a, v.reasons.get(v.reasons.size() > 1 && v.reasons.get(0) == Reason.OUTSIDE ? 1 : 0));
                return row(ok ? Tone.QUIET : v.tone, a.name, say, x -> open(a.id), a.id);
            }
        });
        moving = l; page.addView(l, new LinearLayout.LayoutParams(-1, 0, 1)); return page;
    }

    private View chip(int f) {
        boolean here = filter == f; String name = f == WORTH ? getString(R.string.c_worth) + (apps == null ? "" : " " + worth()) : f == YOURS ? getString(R.string.c_yours) : f == OFFLINE ? getString(R.string.c_offline) : f == BUILT_IN ? getString(R.string.c_built_in) : Words.power(this, Power.values()[f]);
        TextView t = text(name, 14, here, here ? R.color.paper : R.color.ink); t.setSingleLine(true); t.setGravity(Gravity.CENTER); t.setMinHeight(dp(40)); t.setPadding(dp(14), 0, dp(14), 0); t.setBackground(shape(here, R.color.ink)); t.setSelected(here);
        t.setOnClickListener(v -> { filter = f; places.remove(APPS + "|" + f + "|"); draw(); }); LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-2, -2); p.rightMargin = dp(8); t.setLayoutParams(p); return t;
    }

    private View card() {
        final String id = card; App a = apps == null ? null : apps.get(id); LinearLayout page = column(), in = inner();
        page.addView(title(a == null ? name(id) : a.name, true));
        if (a == null) { page.addView(wide(note(getString(apps == null ? R.string.reading : R.string.a_gone)))); return page; }
        Verdict v = Rules.judge(a); boolean cut = store.cut().contains(id), waits = store.waiting().contains(id), fine = store.set("fine").contains(id), net = store.flag("net", false) && store.on();
        LinearLayout first = new LinearLayout(this); first.setGravity(Gravity.CENTER_VERTICAL); ImageView p = new ImageView(this); icon(p, id); first.addView(p, new LinearLayout.LayoutParams(dp(52), dp(52)));
        LinearLayout two = column(); two.setPadding(dp(14), 0, 0, 0);
        two.addView(text(getString(v.tone == Tone.BAD ? R.string.v_bad : v.tone == Tone.DOUBT ? R.string.v_doubt : a.builtIn() ? R.string.v_built_in : R.string.v_quiet), 18, true, v.tone == Tone.BAD ? R.color.bad : R.color.ink)); two.addView(text(id, 12, false, R.color.sub));
        first.addView(two); in.addView(first);
        LinearLayout choices = new Flow(this); choices.setPadding(0, dp(16), 0, dp(4));
        if (waits) choices.addView(button(R.string.keep, true, x -> Guard.wake(this, Guard.KEEP, id)));
        if (cut) choices.addView(button(R.string.let, false, x -> Guard.wake(this, Guard.LET, id)));
        else if (!a.builtIn()) choices.addView(button(R.string.cut, v.tone == Tone.BAD, x -> { if (net) Guard.wake(this, Guard.CUT, id); else { after = id; net(); } }));
        choices.addView(button(R.string.a_settings, false, x -> go(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + id)))));
        if (!a.builtIn()) choices.addView(button(R.string.uninstall, false, x -> go(new Intent(Intent.ACTION_DELETE, Uri.parse("package:" + id)))));
        if (v.tone != Tone.QUIET) choices.addView(button(fine ? R.string.a_not_fine : R.string.a_fine, false, x -> { store.fine(id, !fine); draw(); }));
        in.addView(choices);
        if (cut) in.addView(row(net && Guard.closed ? Tone.GOOD : Tone.DOUBT, getString(R.string.offline), getString(!net ? R.string.a_cut_open : Guard.closed ? R.string.a_cut : R.string.g_net_soon), null));
        if (!v.reasons.isEmpty() && v.tone != Tone.QUIET) { in.addView(heading(R.string.a_why)); for (Reason r : v.reasons) in.addView(note("• " + Words.reason(this, a, r))); in.addView(note(getString(R.string.a_guess))); }
        in.addView(heading(R.string.a_can)); int n = 0;
        for (Power w : a.has) { n++; in.addView(row(w.special() ? Tone.DOUBT : Tone.QUIET, Words.power(this, w), Words.about(this, w), w.special() ? x -> go(where(w, id)) : null)); }
        if (n == 0) in.addView(note(getString(R.string.a_can_nothing)));
        if (!a.wants.isEmpty()) { in.addView(heading(R.string.a_wants)); List<String> l = new ArrayList<>(); for (Power w : a.wants) l.add(Words.power(this, w)); in.addView(note(join(l))); }
        in.addView(heading(R.string.a_facts)); in.addView(note(Words.origin(this, a)));
        in.addView(note(getString(R.string.a_dates, day(a.installed), day(a.updated))));
        if (!a.icon && !a.builtIn()) in.addView(note(getString(R.string.r_hidden)));
        TextView data = note(""); in.addView(data); traffic(data, a);
        List<Event> mine = new ArrayList<>(); for (Event e : store.events()) if (e.app.equals(id) && mine.size() < 8) mine.add(e);
        if (!mine.isEmpty()) { in.addView(heading(R.string.tab_events)); for (Event e : mine) in.addView(event(e)); }
        ScrollView s = scroll(in); page.addView(s, new LinearLayout.LayoutParams(-1, 0, 1)); return page;
    }

    private void traffic(TextView t, App a) {
        if (!Phone.mayAskUsage(this)) { t.setText(R.string.a_usage); t.setOnClickListener(v -> go(new Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS))); return; }
        Long known = sent.get(a.id); if (known != null) { t.setText(getString(R.string.a_sent, Formatter.formatShortFileSize(this, known))); return; }
        work.execute(() -> { long b = Phone.sent(this, a.uid); main.post(() -> { if (b >= 0) { sent.put(a.id, b); t.setText(getString(R.string.a_sent, Formatter.formatShortFileSize(this, b))); } }); });
    }

    // The page of Android where this power can be taken away.
    private static Intent where(Power w, String id) {
        Uri u = Uri.parse("package:" + id);
        switch (w) {
            case SCREEN: return new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS);
            case NOTIFICATIONS: return new Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS);
            case OVERLAY: return new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, u);
            case INSTALL: return new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, u);
            case ALL_FILES: return new Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, u);
            case USAGE: return new Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS);
            default: return new Intent(Settings.ACTION_SECURITY_SETTINGS);
        }
    }

    private View events() {
        LinearLayout page = column(), in = inner(); page.addView(title(getString(R.string.tab_events), false)); String day = ""; List<Event> all = store.events();
        for (Event e : all) { String d = DateUtils.isToday(e.time) ? getString(R.string.today) : DateUtils.formatDateTime(this, e.time, DateUtils.FORMAT_SHOW_WEEKDAY | DateUtils.FORMAT_SHOW_DATE); if (!d.equals(day)) { TextView h = heading(0); h.setText(d); in.addView(h); day = d; } in.addView(event(e)); }
        if (all.isEmpty()) in.addView(note(getString(R.string.nothing)));
        else { LinearLayout f = new Flow(this); f.setPadding(0, dp(20), 0, 0); f.addView(button(R.string.forget, false, v -> new AlertDialog.Builder(this).setMessage(R.string.forget_ask).setPositiveButton(R.string.forget, (d, k) -> store.forget()).setNegativeButton(R.string.cancel, null).show())); in.addView(f); in.addView(note(getString(R.string.forget_text))); }
        page.addView(scroll(in), new LinearLayout.LayoutParams(-1, 0, 1)); return page;
    }

    // ---- the phone itself ----
    private static final class Health { Tone tone; String title, text; Intent go; Health(Tone t, String a, String b, Intent g) { tone = t; title = a; text = b; go = g; } }

    private List<Health> health() {
        List<Health> l = new ArrayList<>(); Calendar c = Calendar.getInstance(); int age = Rules.age(Build.VERSION.SECURITY_PATCH, c.get(Calendar.YEAR), c.get(Calendar.MONTH) + 1);
        l.add(new Health(age < 0 || age > 11 ? Tone.BAD : age > 3 ? Tone.DOUBT : Tone.GOOD, age <= 3 && age >= 0 ? getString(R.string.h_patch_good) : age < 0 ? getString(R.string.h_patch_unknown) : getResources().getQuantityString(R.plurals.h_patch_old, age, age), getString(R.string.h_patch_text, Build.VERSION.SECURITY_PATCH, Build.VERSION.RELEASE), new Intent(Settings.ACTION_DEVICE_INFO_SETTINGS)));
        boolean lock = Phone.screenLock(this); l.add(new Health(lock ? Tone.GOOD : Tone.BAD, getString(lock ? R.string.h_lock_good : R.string.h_lock_bad), getString(lock ? R.string.h_lock_good_text : R.string.h_lock_bad_text), new Intent(Settings.ACTION_SECURITY_SETTINGS)));
        boolean wifi = Phone.on(this, "adb_wifi_enabled"), usb = Phone.on(this, Settings.Global.ADB_ENABLED);
        l.add(new Health(wifi ? Tone.BAD : usb ? Tone.DOUBT : Tone.GOOD, getString(wifi ? R.string.h_debug_wifi : usb ? R.string.h_debug_usb : R.string.h_debug_good), getString(wifi || usb ? R.string.h_debug_text : R.string.h_debug_good_text), wifi || usb ? new Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS) : null));
        return l;
    }
    private Health worst() { Health w = null; for (Health h : health()) if (w == null || h.tone.ordinal() > w.tone.ordinal()) w = h; return w; }

    private View phone() {
        LinearLayout page = column(), in = inner(); page.addView(title(getString(R.string.tab_phone), false)); boolean on = store.on(), net = store.flag("net", false);
        for (Health h : health()) in.addView(row(h.tone, h.title, h.text, h.go == null ? null : v -> go(h.go)));
        in.addView(heading(R.string.settings));
        in.addView(toggle(R.string.o_guard, R.string.o_guard_text, on, true, v -> { if (on) stop(); else start(); }));
        in.addView(toggle(R.string.o_net, R.string.o_net_text, net, on, v -> { if (net) { store.turn("net", false); Guard.tell(this); } else net(); }));
        in.addView(toggle(R.string.o_hold, R.string.o_hold_text, net && store.holdsNew(), on && net, v -> store.turn("hold", !store.holdsNew())));
        boolean usage = Phone.mayAskUsage(this), battery = getSystemService(PowerManager.class).isIgnoringBatteryOptimizations(getPackageName());
        in.addView(row(usage ? Tone.GOOD : Tone.QUIET, getString(R.string.o_usage), getString(usage ? R.string.o_usage_on : R.string.o_usage_off), v -> go(new Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS))));
        in.addView(row(battery ? Tone.GOOD : Tone.QUIET, getString(R.string.o_battery), getString(battery ? R.string.o_battery_on : R.string.o_battery_off), v -> go(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS))));
        in.addView(heading(R.string.cannot)); in.addView(note(getString(R.string.cannot_text)));
        in.addView(heading(R.string.about)); in.addView(note(getString(R.string.about_text, version())));
        LinearLayout f = new Flow(this); f.setPadding(0, dp(8), 0, 0); f.addView(button(R.string.source, false, v -> go(new Intent(Intent.ACTION_VIEW, Uri.parse("https://github.com/Grypa-JJ/straznik"))))); in.addView(f);
        page.addView(scroll(in), new LinearLayout.LayoutParams(-1, 0, 1)); return page;
    }

    private String version() { try { return getPackageManager().getPackageInfo(getPackageName(), 0).versionName; } catch (PackageManager.NameNotFoundException e) { return ""; } }

    // ---- starting, stopping and the two questions of Android ----
    private void start() {
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED && !store.flag("askedNotes", false)) { store.turn("askedNotes", true); requestPermissions(new String[] { Manifest.permission.POST_NOTIFICATIONS }, ASK_NOTES); return; }
        store.turn("on", true); store.add(Store.Kind.STARTED, "", "", "", false); Guard.wake(this, "", "");
    }
    @Override public void onRequestPermissionsResult(int code, String[] names, int[] answers) { if (code == ASK_NOTES) start(); }       // also without notifications the window shows everything

    private void stop() {
        new AlertDialog.Builder(this).setMessage(store.cut().isEmpty() ? R.string.stop_ask : R.string.stop_ask_cut).setNegativeButton(R.string.cancel, null)
            .setPositiveButton(R.string.stop, (d, k) -> { store.turn("on", false); store.add(Store.Kind.STOPPED, "", "", "", false); Guard.wake(this, Guard.STOP, ""); }).show();
    }

    private String after = "";           // the app to cut off as soon as Android agrees
    private void net() {
        boolean other = Guard.otherVpn(this);
        new AlertDialog.Builder(this).setTitle(R.string.net_title).setMessage(getString(R.string.net_text) + (other ? "\n\n" + getString(R.string.net_other) : "")).setNegativeButton(R.string.cancel, (d, k) -> after = "").setOnCancelListener(d -> after = "")
            .setPositiveButton(R.string.next, (d, k) -> { Intent i = VpnService.prepare(this); if (i == null) onActivityResult(ASK_VPN, RESULT_OK, null); else try { startActivityForResult(i, ASK_VPN); } catch (ActivityNotFoundException e) { no(); } }).show();
    }
    @Override protected void onActivityResult(int code, int result, Intent data) {
        if (code != ASK_VPN) return;
        String id = after; after = "";
        if (result != RESULT_OK) { no(); return; }
        store.turn("net", true); if (store.seenVpn()) getSystemService(NotificationManager.class).cancel("", Guard.ME); if (!store.on()) { store.turn("on", true); store.add(Store.Kind.STARTED, "", "", "", false); }
        if (id.isEmpty()) Guard.wake(this, Guard.DOOR, ""); else Guard.wake(this, Guard.CUT, id);
    }
    private void no() { new AlertDialog.Builder(this).setMessage(R.string.net_no).setPositiveButton(R.string.understood, null).show(); }

    private void go(Intent i) { try { startActivity(i); } catch (ActivityNotFoundException | SecurityException e) { try { startActivity(new Intent(Settings.ACTION_SETTINGS)); } catch (ActivityNotFoundException x) { /* a phone without settings */ } } }
    private void open(String id) { card = id; places.remove(tab + "|" + filter + "|" + id); draw(); }
    private void page(int n) { tab = n; card = ""; draw(); }
    private String name(String id) { App a = apps == null ? null : apps.get(id); return a == null ? Phone.name(this, id) : a.name; }

    // ---- parts ----
    private int dp(float v) { return Math.round(v * getResources().getDisplayMetrics().density); }
    private boolean night() { return (getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES; }
    private static String join(List<String> l) { StringBuilder b = new StringBuilder(); for (String s : l) b.append(b.length() > 0 ? ", " : "").append(s); return b.toString(); }
    private String day(long t) { return DateUtils.formatDateTime(this, t, DateUtils.FORMAT_SHOW_DATE | DateUtils.FORMAT_SHOW_YEAR | DateUtils.FORMAT_ABBREV_MONTH); }

    private void bars(boolean dark) {          // dark signs on a light bar, or the other way round
        Window w = getWindow(); int f = View.SYSTEM_UI_FLAG_LAYOUT_STABLE | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION;
        if (dark) f |= View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR;
        if (!night()) f |= View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR;
        w.getDecorView().setSystemUiVisibility(f);
    }

    private LinearLayout column() { LinearLayout l = new LinearLayout(this); l.setOrientation(LinearLayout.VERTICAL); return l; }
    // On a tablet or a phone turned sideways the lines stay short enough to read.
    private void side(View v, int least) { int w = getResources().getConfiguration().screenWidthDp, p = dp(Math.max(least, (w - 640) / 2)); v.setPadding(p, v.getPaddingTop(), p, v.getPaddingBottom()); }
    private LinearLayout inner() { LinearLayout l = column(); side(l, 20); l.setPadding(l.getPaddingLeft(), dp(4), l.getPaddingRight(), dp(28)); return l; }
    private ScrollView scroll(View v) { ScrollView s = new ScrollView(this); s.addView(v); moving = s; return s; }
    private View line() { View v = new View(this); v.setBackgroundColor(getColor(R.color.line)); v.setLayoutParams(new LinearLayout.LayoutParams(-1, Math.max(1, dp(1)))); return v; }

    private TextView text(String s, float size, boolean bold, int color) {
        TextView t = new TextView(this); t.setText(s); t.setTextSize(TypedValue.COMPLEX_UNIT_SP, size); t.setTextColor(getColor(color)); t.setLineSpacing(0, 1.12f); if (bold) t.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL)); return t;
    }
    private TextView heading(int s) { TextView t = text(s == 0 ? "" : getString(s), 18, true, R.color.ink); t.setPadding(0, dp(22), 0, dp(4)); if (Build.VERSION.SDK_INT >= 28) t.setAccessibilityHeading(true); return t; }
    private TextView note(String s) { TextView t = text(s, 14, false, R.color.sub); t.setPadding(0, dp(5), 0, dp(5)); return t; }

    private View wide(View v) { side(v, 20); return v; }       // for texts outside of inner()

    private View title(String s, boolean back) {
        LinearLayout l = new LinearLayout(this); l.setGravity(Gravity.CENTER_VERTICAL); l.setMinimumHeight(dp(60)); side(l, back ? 6 : 20);
        if (back) { ImageView b = new ImageView(this); b.setImageResource(R.drawable.ic_back); b.setImageTintList(ColorStateList.valueOf(getColor(R.color.ink))); b.setScaleType(ImageView.ScaleType.CENTER); b.setContentDescription(getString(R.string.back)); b.setBackground(touch()); b.setOnClickListener(v -> onBackPressed()); l.addView(b, new LinearLayout.LayoutParams(dp(48), dp(48))); }
        TextView t = text(s, 22, true, R.color.ink); if (Build.VERSION.SDK_INT >= 28) t.setAccessibilityHeading(true); l.addView(t, new LinearLayout.LayoutParams(0, -2, 1)); return l;
    }

    private Drawable touch() { TypedValue v = new TypedValue(); getTheme().resolveAttribute(android.R.attr.selectableItemBackground, v, true); return getDrawable(v.resourceId); }
    private Drawable shape(boolean full, int color) {
        GradientDrawable g = new GradientDrawable(), mask = new GradientDrawable(); g.setCornerRadius(dp(8)); mask.setCornerRadius(dp(8)); mask.setColor(0xFFFFFFFF);
        if (full) g.setColor(getColor(color)); else g.setStroke(dp(1), getColor(color));
        return new RippleDrawable(ColorStateList.valueOf(0x33808080), g, mask);
    }

    private boolean onScene() { return tab == DUTY && card.isEmpty(); }
    private Button button(int s, boolean full, View.OnClickListener go) {
        int ink = onScene() ? R.color.on_scene : R.color.ink; Button b = new Button(this); b.setText(s); b.setAllCaps(false); b.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15); b.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL)); b.setStateListAnimator(null);
        b.setTextColor(getColor(full ? onScene() ? R.color.on_scene_button : R.color.paper : ink)); b.setBackground(shape(full, ink)); b.setMinHeight(dp(48)); b.setMinimumHeight(dp(48)); b.setMinWidth(0); b.setMinimumWidth(0); b.setPadding(dp(18), dp(6), dp(18), dp(6)); b.setOnClickListener(go); return b;
    }

    private View row(Tone tone, String title, String say, View.OnClickListener go) { return row(tone, title, say, go, null); }
    private View row(Tone tone, String title, String say, View.OnClickListener go, String app) {
        LinearLayout l = new LinearLayout(this); l.setGravity(Gravity.CENTER_VERTICAL); l.setMinimumHeight(dp(56)); int p = app == null ? 0 : dp(16); l.setPadding(p, dp(9), p, dp(9));
        if (app != null) { ImageView i = new ImageView(this); icon(i, app); LinearLayout.LayoutParams w = new LinearLayout.LayoutParams(dp(40), dp(40)); w.rightMargin = dp(14); l.addView(i, w); } else if (tone != null) l.addView(dot(tone, true));
        LinearLayout two = column(); two.addView(text(title, 16, true, R.color.ink)); if (!say.isEmpty()) two.addView(text(say, 14, false, R.color.sub)); l.addView(two, new LinearLayout.LayoutParams(0, -2, 1));
        if (app != null && tone != Tone.QUIET) l.addView(dot(tone, false));
        if (go != null) { l.setBackground(touch()); l.setOnClickListener(go); } return l;
    }
    private View dot(Tone t, boolean before) {
        View v = new View(this); GradientDrawable g = new GradientDrawable(); g.setShape(GradientDrawable.OVAL); g.setColor(getColor(t == Tone.GOOD ? R.color.good : t == Tone.DOUBT ? R.color.doubt : t == Tone.BAD ? R.color.bad : R.color.quiet)); v.setBackground(g);
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(dp(10), dp(10)); if (before) p.rightMargin = dp(14); else p.leftMargin = dp(12); v.setLayoutParams(p); return v;
    }

    private View event(Event e) {
        LinearLayout l = new LinearLayout(this); l.setPadding(0, dp(8), 0, dp(8)); l.setMinimumHeight(dp(48)); TextView t = text(DateUtils.formatDateTime(this, e.time, DateUtils.FORMAT_SHOW_TIME), 13, false, R.color.sub); t.setMinWidth(dp(56)); t.setPadding(0, dp(2), dp(8), 0); l.addView(t);
        LinearLayout two = column(); two.addView(text(Words.title(this, e), 15, true, e.alarm ? R.color.bad : R.color.ink)); String say = Words.text(this, e); if (!say.isEmpty()) two.addView(text(say, 14, false, R.color.sub)); l.addView(two, new LinearLayout.LayoutParams(0, -2, 1));
        if (!e.app.isEmpty() && !e.app.equals(card)) { l.setBackground(touch()); l.setOnClickListener(v -> open(e.app)); } return l;
    }

    private View toggle(int title, int say, boolean on, boolean can, View.OnClickListener go) {
        LinearLayout l = (LinearLayout) row(null, getString(title), getString(say), can ? go : null); Switch s = new Switch(this); s.setChecked(on); s.setEnabled(can); s.setClickable(false); s.setFocusable(false); s.setContentDescription(getString(title)); s.setPadding(dp(12), 0, 0, 0); l.addView(s); if (!can) l.setAlpha(0.55f); return l;
    }

    private void icon(ImageView v, String id) {
        v.setTag(id); v.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO); Drawable d = icons.get(id); if (d != null) { v.setImageDrawable(d); return; }
        pictures.execute(() -> { Drawable n; try { n = getPackageManager().getApplicationIcon(id); } catch (PackageManager.NameNotFoundException e) { return; } main.post(() -> { icons.put(id, n); if (id.equals(v.getTag())) v.setImageDrawable(n); }); });
    }

    // Buttons side by side, and below each other when there is no room.
    private static final class Flow extends LinearLayout {
        private final int gap; Flow(Context c) { super(c); gap = Math.round(8 * c.getResources().getDisplayMetrics().density); }
        private int place(int width, boolean move) {
            int x = 0, y = 0, high = 0, room = width - getPaddingLeft() - getPaddingRight();
            for (int i = 0; i < getChildCount(); i++) {
                View v = getChildAt(i); int w = Math.min(v.getMeasuredWidth(), room), h = v.getMeasuredHeight();
                if (x > 0 && x + w > room) { x = 0; y += high + gap; high = 0; }
                if (move) v.layout(getPaddingLeft() + x, getPaddingTop() + y, getPaddingLeft() + x + w, getPaddingTop() + y + h);
                x += w + gap; high = Math.max(high, h);
            }
            return y + high + getPaddingTop() + getPaddingBottom();
        }
        @Override protected void onMeasure(int w, int h) { int room = MeasureSpec.getSize(w); for (int i = 0; i < getChildCount(); i++) getChildAt(i).measure(MeasureSpec.makeMeasureSpec(room - getPaddingLeft() - getPaddingRight(), MeasureSpec.AT_MOST), MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED)); setMeasuredDimension(room, place(room, false)); }
        @Override protected void onLayout(boolean c, int l, int t, int r, int b) { place(r - l, true); }
    }
}
