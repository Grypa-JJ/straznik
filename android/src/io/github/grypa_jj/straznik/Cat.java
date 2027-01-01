package io.github.grypa_jj.straznik;

import android.animation.ValueAnimator;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.view.View;

import org.xmlpull.v1.XmlPullParser;
import org.xmlpull.v1.XmlPullParserException;
import org.xmlpull.v1.XmlPullParserFactory;

import java.io.IOException;
import java.io.InputStream;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

// The cat. There is one drawing for Windows and Android, look/cat.xaml, and this class knows the few shapes that it uses.
final class Cat extends View {
    enum Mood { OFF, CALM, ASK, ALARM }

    private static final float W = 254, H = 222;
    private static final class Node {
        String name = "", text = ""; final List<Node> inside = new ArrayList<>(); Path path; int fill, stroke; float width, left, top, w, h; boolean shown = true;
        char turn; float cx, cy, x, y = 0; String turnName = "";      // turn: r, s or t, as in RotateTransform, ScaleTransform, TranslateTransform
    }

    private final Map<String, Node> names = new HashMap<>(), turns = new HashMap<>(); private final Map<String, Integer> colors = new HashMap<>();
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG); private Node root; private String program = ""; private int beat; private boolean alarm; private float empty;      // empty: above the cat, left out

    Cat(Context c) {
        super(c);
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);      // the words next to the cat say the same
        try (InputStream in = c.getAssets().open("cat.xaml")) { root = read(in); } catch (IOException | XmlPullParserException e) { throw new IllegalStateException(e); }
        set(Mood.OFF, "");
    }

    // program: the name of an app under the paw, "": none
    void set(Mood m, String program) {
        boolean sleeps = m == Mood.OFF, holds = !program.isEmpty(); alarm = m == Mood.ALARM; this.program = program;
        show("awake", !sleeps); show("asleep", sleeps); show("plain", false); show("camera", false); show("microphone", false);
        show("program", !sleeps && holds); show("paper", !sleeps && !holds);
        show("arm", true); show("rest", false);
        turns.get("earLeft").x = alarm ? -20 : 0; turns.get("earRight").x = alarm ? 20 : 0;
        turns.get("gaze").x = alarm ? 0 : -4; turns.get("gaze").y = alarm ? 0 : 2;
        empty = sleeps ? 82 : 14; requestLayout(); invalidate();
    }
    private void show(String name, boolean on) { names.get(name).shown = on; }

    // ---- life ----
    private final Runnable idle = new Runnable() {
        @Override public void run() {
            if (ValueAnimator.areAnimatorsEnabled()) { swing(turns.get("lids"), true, 180, 1, 0.08f, 1); if (++beat % 3 == 0) swing(turns.get("tail"), false, 1050, 0, 7, -4, 0); }
            postDelayed(this, 4000);
        }
    };
    private void swing(Node t, boolean vertical, int time, float... way) {
        ValueAnimator a = ValueAnimator.ofFloat(way); a.setDuration(time);
        a.addUpdateListener(v -> { float f = (Float) v.getAnimatedValue(); if (vertical) t.y = f; else t.x = f; invalidate(); });
        a.start();
    }
    @Override protected void onAttachedToWindow() { super.onAttachedToWindow(); postDelayed(idle, 4000); }
    @Override protected void onDetachedFromWindow() { removeCallbacks(idle); super.onDetachedFromWindow(); }

    // ---- drawing ----
    @Override protected void onMeasure(int w, int h) {
        int high = MeasureSpec.getSize(h); setMeasuredDimension(Math.round(high * W / H), Math.round(high * (H - empty) / H));
    }
    @Override protected void onDraw(Canvas c) { float s = getHeight() / (H - empty); c.scale(s, s); c.translate(2, -empty); draw(c, root); }

    private void draw(Canvas c, Node n) {
        if (!n.shown) return;
        c.save();
        if (n.turn == 'r') c.rotate(n.x, n.cx, n.cy); else if (n.turn == 's') c.scale(1, n.y, 0, n.cy); else if (n.turn == 't') c.translate(n.x, n.y);
        if (n.path != null) {
            if (alarm && n.name.startsWith("pupil")) c.scale(16 / n.w, 1, n.left + n.w / 2, 0);      // wide eyes
            if (n.fill != 0) { paint.setStyle(Paint.Style.FILL); paint.setColor(n.fill); c.drawPath(n.path, paint); }
            if (n.stroke != 0) { paint.setStyle(Paint.Style.STROKE); paint.setStrokeWidth(n.width); paint.setStrokeCap(Paint.Cap.ROUND); paint.setStrokeJoin(Paint.Join.ROUND); paint.setColor(n.stroke); c.drawPath(n.path, paint); }
        } else if (n.name.equals("name") && !program.isEmpty()) {
            paint.setStyle(Paint.Style.FILL); paint.setColor(n.fill); paint.setTextSize(11); paint.setTypeface(Typeface.DEFAULT); paint.setTextAlign(Paint.Align.LEFT);
            int k = paint.breakText(program, true, n.w, null); String t = k < program.length() ? program.substring(0, Math.max(1, k - 1)) + "…" : program;
            c.drawText(t, n.left + (n.w - paint.measureText(t)) / 2, n.top + 11, paint);
        }
        for (Node i : n.inside) draw(c, i);
        c.restore();
    }

    // ---- reading the drawing ----
    private Node read(InputStream in) throws IOException, XmlPullParserException {
        XmlPullParser x = XmlPullParserFactory.newInstance().newPullParser(); x.setInput(in, "utf-8");
        ArrayDeque<Node> open = new ArrayDeque<>(); Node top = null;
        for (int e = x.next(); e != XmlPullParser.END_DOCUMENT; e = x.next()) {
            String tag = x.getName();
            if (e == XmlPullParser.END_TAG && (tag.equals("Canvas") || shape(tag))) open.pop();
            if (e != XmlPullParser.START_TAG) continue;
            if (tag.equals("SolidColorBrush")) colors.put(x.getAttributeValue(null, "x:Key"), Color.parseColor(x.getAttributeValue(null, "Color")));
            else if (tag.endsWith("Transform") && !tag.contains(".")) {
                Node n = open.peek(); n.turn = Character.toLowerCase(tag.charAt(0)); n.cx = number(x, "CenterX"); n.cy = number(x, "CenterY"); if (n.turn == 's') n.y = 1;
                turns.put(x.getAttributeValue(null, "x:Name"), n);
            } else if (tag.equals("Canvas") || shape(tag)) {
                Node n = new Node(); String name = x.getAttributeValue(null, "x:Name"); if (name != null) { n.name = name; names.put(name, n); }
                n.left = number(x, "Canvas.Left"); n.top = number(x, "Canvas.Top"); n.w = number(x, "Width"); n.h = number(x, "Height"); n.width = Math.max(1, number(x, "StrokeThickness"));
                n.fill = color(x.getAttributeValue(null, tag.equals("TextBlock") ? "Foreground" : "Fill")); n.stroke = color(x.getAttributeValue(null, "Stroke"));
                RectF r = new RectF(n.left, n.top, n.left + n.w, n.top + n.h);
                if (tag.equals("Path")) n.path = path(x.getAttributeValue(null, "Data"));
                else if (tag.equals("Ellipse")) { n.path = new Path(); n.path.addOval(r, Path.Direction.CW); }
                else if (tag.equals("Rectangle")) { n.path = new Path(); n.path.addRoundRect(r, number(x, "RadiusX"), number(x, "RadiusY"), Path.Direction.CW); }
                if (top == null) top = n; else open.peek().inside.add(n);
                open.push(n);
            }
        }
        return top;
    }
    private static boolean shape(String t) { return t.equals("Path") || t.equals("Ellipse") || t.equals("Rectangle") || t.equals("TextBlock"); }
    private static float number(XmlPullParser x, String name) { String v = x.getAttributeValue(null, name); return v == null ? 0 : Float.parseFloat(v); }
    private int color(String v) {
        if (v == null) return 0;
        if (v.startsWith("{")) return colors.get(v.substring(v.indexOf(' ') + 1, v.length() - 1));
        return v.equals("White") ? Color.WHITE : Color.parseColor(v);
    }

    // M L H V C Q Z and half circles drawn with A, all with absolute numbers, as in the drawing.
    static Path path(String d) {
        Path p = new Path(); String[] t = d.replaceAll("([A-Za-z])", " $1 ").trim().split("[\\s,]+"); char c = 'M'; float x = 0, y = 0;
        for (int i = 0; i < t.length; ) {
            if (Character.isLetter(t[i].charAt(0))) c = t[i++].charAt(0);
            if (c == 'Z') { p.close(); continue; }
            int n = c == 'C' ? 6 : c == 'Q' ? 4 : c == 'A' ? 7 : c == 'H' || c == 'V' ? 1 : 2; float[] v = new float[n];
            for (int k = 0; k < n; k++) v[k] = Float.parseFloat(t[i++]);
            switch (c) {
                case 'M': p.moveTo(v[0], v[1]); c = 'L'; break;
                case 'L': p.lineTo(v[0], v[1]); break;
                case 'H': p.lineTo(v[0], y); break;
                case 'V': p.lineTo(x, v[0]); break;
                case 'C': p.cubicTo(v[0], v[1], v[2], v[3], v[4], v[5]); break;
                case 'Q': p.quadTo(v[0], v[1], v[2], v[3]); break;
                case 'A': p.arcTo(new RectF(Math.min(x, v[5]), y - v[1], Math.max(x, v[5]), y + v[1]), x < v[5] ? 180 : 0, v[4] == 0 ? -180 : 180); break;
                default: throw new IllegalArgumentException(d);
            }
            if (c == 'H') x = v[0]; else if (c == 'V') y = v[0]; else { x = v[n - 2]; y = v[n - 1]; }
        }
        return p;
    }
}
