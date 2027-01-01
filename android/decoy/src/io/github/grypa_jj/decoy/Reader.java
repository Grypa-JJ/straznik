package io.github.grypa_jj.decoy;

import android.accessibilityservice.AccessibilityService;
import android.view.accessibility.AccessibilityEvent;

// Could read the screen, and does nothing with it.
public final class Reader extends AccessibilityService {
    @Override public void onAccessibilityEvent(AccessibilityEvent e) { }
    @Override public void onInterrupt() { }
}
