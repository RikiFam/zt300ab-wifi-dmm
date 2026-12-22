package com.rikifam.zt300ab.bridge;

import android.content.Context;
import android.content.SharedPreferences;
import java.net.*;
import java.util.*;

final class BridgeSettings {
    static SharedPreferences prefs(Context c) { return c.getSharedPreferences("bridge", Context.MODE_PRIVATE); }
    static String address(Context c) { return prefs(c).getString("meter", ""); }
    static String prefix(Context c) { return prefs(c).getString("prefix", "127.0.0."); }
    static boolean configured(Context c) {
        return android.bluetooth.BluetoothAdapter.checkBluetoothAddress(address(c)) &&
            prefs(c).getBoolean("enabled", false);
    }
    static boolean validPrefix(String value) {
        if (!value.matches("(?:[0-9]{1,3}\\.){3}")) return false;
        String[] parts = value.split("\\.");
        for (String p : parts) if (Integer.parseInt(p)>255) return false;
        int a=Integer.parseInt(parts[0]),b=Integer.parseInt(parts[1]);
        return a==10 || a==192&&b==168 || a==172&&b>=16&&b<=31;
    }
    static String localAddress() {
        try {
            for (NetworkInterface n : Collections.list(NetworkInterface.getNetworkInterfaces()))
                for (InetAddress a : Collections.list(n.getInetAddresses()))
                    if (a instanceof Inet4Address && a.isSiteLocalAddress()) return a.getHostAddress();
        } catch (SocketException ignored) {}
        return "";
    }
    static String suggestedPrefix() {
        String ip=localAddress();
        return ip.isEmpty() ? "" : ip.substring(0,ip.lastIndexOf('.')+1);
    }
}
