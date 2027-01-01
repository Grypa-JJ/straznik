package io.github.grypa_jj.straznik;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

// The guard returns after a restart of the phone and after an update of Straznik, if it was on.
public final class Boot extends BroadcastReceiver {
    @Override public void onReceive(Context c, Intent i) {
        String a = i.getAction();
        if ((Intent.ACTION_BOOT_COMPLETED.equals(a) || Intent.ACTION_MY_PACKAGE_REPLACED.equals(a)) && Store.of(c).on()) Guard.wake(c, "", "");
    }
}
