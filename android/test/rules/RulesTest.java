package io.github.grypa_jj.straznik;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

// The tests that need no phone: python android/build.py --rules
final class RulesTest {
    private static int count, bad;

    private static void check(String what, boolean ok) { count++; if (!ok) { bad++; System.out.println("FAIL  " + what); } }

    private static Rules.App app(String id, Rules.Origin from, Rules.Power... has) {
        Rules.App a = new Rules.App(); a.id = a.name = id; a.origin = from; a.has.addAll(Arrays.asList(has)); return a;
    }

    private static Map<String, Rules.App> phone(Rules.App... apps) { Map<String, Rules.App> m = new LinkedHashMap<>(); for (Rules.App a : apps) m.put(a.id, a); return m; }

    private static String diff(Map<String, Rules.App> a, Map<String, Rules.App> b) { List<String> l = new ArrayList<>(); for (Rules.Change c : Rules.changes(a, b)) l.add(c.toString()); return String.join(", ", l); }

    public static void main(String[] args) {
        Rules.Origin store = Rules.Origin.STORE, file = Rules.Origin.FILE, own = Rules.Origin.SYSTEM;
        Rules.Power screen = Rules.Power.SCREEN, sms = Rules.Power.SMS, note = Rules.Power.NOTIFICATIONS, over = Rules.Power.OVERLAY;

        check("an ordinary app from a store is quiet", Rules.judge(app("game", store, Rules.Power.CAMERA, Rules.Power.LOCATION)).tone == Rules.Tone.QUIET);
        check("an app from a file alone is not suspicious", Rules.judge(app("tool", file)).tone == Rules.Tone.QUIET);
        check("a password manager from a store is at most worth a look", Rules.judge(app("vault", store, screen, over)).tone != Rules.Tone.BAD);
        check("a messenger that reads text messages is quiet", Rules.judge(app("chat", store, sms, over)).tone == Rules.Tone.QUIET);
        check("an app from a file that reads the screen is bad", Rules.judge(app("update", file, screen)).tone == Rules.Tone.BAD);
        check("codes from notifications and messages, from a file", Rules.judge(app("update", file, sms, note, over)).tone == Rules.Tone.BAD);
        check("an app that came with the phone is never judged", Rules.judge(app("talkback", own, screen, note, over)).points == 0);
        Rules.App asks = app("fresh", file); asks.wants.add(screen); asks.icon = false;
        check("a fresh dropper without an icon is worth checking", Rules.judge(asks).tone == Rules.Tone.DOUBT);

        Rules.App play = app("com.android.vending", own), fake = app("x.y", file), other = app("z", file); play.name = "Google Play"; fake.name = "Gооgle  Рlay"; other.name = "Player";
        Rules.twins(Arrays.asList(play, fake, other));
        check("the same name in other letters is found", fake.twin.equals("Google Play") && other.twin.isEmpty() && play.twin.isEmpty());
        check("an app that pretends to be another one is bad", Rules.judge(fake).tone == Rules.Tone.BAD);

        check("nothing new, nothing said", diff(phone(app("a", store, screen)), phone(app("a", store, screen))).isEmpty());
        check("a new app from a store is no alarm", diff(phone(), phone(app("a", store))).equals("NEW a"));
        check("a new app from a file is an alarm", diff(phone(), phone(app("a", file))).equals("NEW a !"));
        check("reading the screen is an alarm, also from a store", diff(phone(app("a", store)), phone(app("a", store, screen))).equals("GAINED a SCREEN !"));
        check("drawing over others is an alarm only from outside", diff(phone(app("a", store), app("b", file)), phone(app("a", store, over), app("b", file, over))).equals("GAINED a OVERLAY, GAINED b OVERLAY !"));
        check("a part of the phone is no alarm", diff(phone(app("a", own)), phone(app("a", own, screen))).equals("GAINED a SCREEN"));
        check("ordinary permissions are the user's business", diff(phone(app("a", store)), phone(app("a", store, sms, Rules.Power.CAMERA))).isEmpty());
        Rules.App more = app("a", store); more.wants.add(screen);
        check("an update that wants more is noted", diff(phone(app("a", store)), phone(more)).equals("WANTS_MORE a SCREEN"));
        check("switched off, still wanted: nothing new", diff(phone(app("a", store, screen)), phone(more)).isEmpty());
        check("a removed app is noted", diff(phone(app("a", store), app("b", own)), phone()).equals("GONE a"));

        check("the age of the security update", Rules.age("2026-11-05", 2027, 1) == 2 && Rules.age("2027-02-01", 2027, 1) == 0 && Rules.age("", 2027, 1) == -1);

        System.out.println(bad == 0 ? "ALL OK (" + count + " rules)" : "FAILED: " + bad);
        if (bad > 0) System.exit(1);
    }
}
