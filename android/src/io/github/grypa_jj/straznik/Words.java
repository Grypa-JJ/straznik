package io.github.grypa_jj.straznik;

import android.content.Context;
import android.text.format.DateUtils;

import io.github.grypa_jj.straznik.Rules.App;
import io.github.grypa_jj.straznik.Rules.Power;
import io.github.grypa_jj.straznik.Rules.Reason;
import io.github.grypa_jj.straznik.Store.Event;

// Facts in plain words. Events are stored without words, so the language can change later.
final class Words {
    private Words() { }

    private static final int[] POWER = { R.string.p_screen, R.string.p_notifications, R.string.p_admin, R.string.p_overlay, R.string.p_install, R.string.p_all_files, R.string.p_usage, R.string.p_sms, R.string.p_calls,
        R.string.p_camera, R.string.p_microphone, R.string.p_location, R.string.p_contacts, R.string.p_calendar, R.string.p_photos, R.string.p_phone, R.string.p_body };
    private static final int[] ABOUT = { R.string.d_screen, R.string.d_notifications, R.string.d_admin, R.string.d_overlay, R.string.d_install, R.string.d_all_files, R.string.d_usage, R.string.d_sms, R.string.d_calls, 0, 0, 0, 0, 0, 0, 0, 0 };

    static String power(Context c, Power p) { return c.getString(POWER[p.ordinal()]); }
    static String about(Context c, Power p) { int s = ABOUT[p.ordinal()]; return s == 0 ? "" : c.getString(s); }

    static String reason(Context c, App a, Reason r) {
        switch (r) {
            case OUTSIDE: return origin(c, a);
            case PRETENDS: return c.getString(R.string.r_pretends, a.twin);
            case SCREEN: return c.getString(R.string.r_screen);
            case NOTIFICATIONS: return c.getString(R.string.r_notifications);
            case ADMIN: return c.getString(R.string.r_admin);
            case SMS: return c.getString(R.string.r_sms);
            case OVERLAY: return c.getString(R.string.r_overlay);
            case INSTALL: return c.getString(R.string.r_install);
            case WANTS_SCREEN: return c.getString(R.string.r_wants_screen);
            case HIDDEN: return c.getString(R.string.r_hidden);
            case TEST_KEY: return c.getString(R.string.r_test_key);
            default: return c.getString(R.string.r_old);
        }
    }

    static String origin(Context c, App a) {
        switch (a.origin) {
            case SYSTEM: return c.getString(R.string.from_phone);
            case STORE: return c.getString(R.string.from_store, a.from);
            case FILE: return a.from.isEmpty() ? c.getString(R.string.from_file) : c.getString(R.string.from_app, a.from);
            default: return c.getString(R.string.from_computer);
        }
    }

    static String title(Context c, Event e) {
        switch (e.kind) {
            case NEW: return c.getString(R.string.e_new, e.name);
            case GAINED: return c.getString(gained(e), e.name);
            case WANTS_MORE: return c.getString(R.string.e_wants, e.name);
            case GONE: return c.getString(R.string.e_gone, e.name);
            case CUT: return c.getString(R.string.e_cut, e.name);
            case LET: return c.getString(R.string.e_let, e.name);
            case CAMERA: return c.getString(R.string.e_camera);
            case MICROPHONE: return c.getString(R.string.e_microphone);
            case CAMERA_DARK: return c.getString(R.string.e_camera_dark);
            case DEBUGGING: return c.getString(R.string.e_debugging);
            case WIFI_DEBUGGING: return c.getString(R.string.e_wifi_debugging);
            case VPN_LOST: return c.getString(R.string.e_vpn);
            case VPN_TAKEN_BACK: return c.getString(R.string.e_vpn_back);
            case STARTED: return c.getString(R.string.e_started);
            default: return c.getString(R.string.e_stopped);
        }
    }

    private static int gained(Event e) {
        switch (Power.valueOf(e.extra)) {
            case SCREEN: return R.string.e_screen;
            case NOTIFICATIONS: return R.string.e_notifications;
            case ADMIN: return R.string.e_admin;
            case OVERLAY: return R.string.e_overlay;
            case INSTALL: return R.string.e_install;
            case ALL_FILES: return R.string.e_all_files;
            default: return R.string.e_usage;
        }
    }

    static String text(Context c, Event e) {
        switch (e.kind) {
            case NEW: return c.getString(e.extra.endsWith("held") ? R.string.t_held : e.extra.startsWith("SYSTEM") || e.extra.startsWith("STORE") ? R.string.t_store : R.string.t_outside);
            case GAINED: return about(c, Power.valueOf(e.extra)) + (e.alarm ? " " + c.getString(R.string.t_gained) : "");
            case WANTS_MORE: return c.getString(R.string.t_wants, power(c, Power.valueOf(e.extra)));
            case CAMERA: case MICROPHONE: {
                String time = DateUtils.formatElapsedTime(Long.parseLong(e.extra));
                return e.name.isEmpty() ? c.getString(R.string.t_used, time) : c.getString(R.string.t_used_by, time, e.name);
            }
            case CAMERA_DARK: return c.getString(R.string.t_camera_dark);
            case DEBUGGING: return c.getString(R.string.t_debugging);
            case WIFI_DEBUGGING: return c.getString(R.string.t_wifi_debugging);
            case VPN_LOST: return c.getString(R.string.t_vpn);
            case VPN_TAKEN_BACK: return c.getString(R.string.t_vpn_back);
            default: return "";
        }
    }
}
