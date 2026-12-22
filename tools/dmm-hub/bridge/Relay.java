package com.rikifam.zt300ab.bridge;

import android.util.Log;
import android.content.Context;
import java.io.*;
import java.net.*;
import java.nio.ByteBuffer;
import java.util.concurrent.*;

/** Each client receives the latest 8-byte UTC timestamp and the original 11 LCD bytes. */
final class Relay {
    private final ExecutorService pool = Executors.newCachedThreadPool();
    private final CopyOnWriteArrayList<Peer> peers = new CopyOnWriteArrayList<>();
    private volatile ServerSocket listener;
    private volatile boolean closed;
    private final String prefix;

    Relay(Context context) { prefix = BridgeSettings.prefix(context); pool.execute(this::listen); }

    private void listen() {
        while (!closed) {
            try (ServerSocket server = new ServerSocket()) {
                listener = server;
                server.setReuseAddress(true);
                server.bind(new InetSocketAddress(8799));
                while (!closed) {
                    Socket socket = server.accept();
                    String ip = socket.getInetAddress().getHostAddress();
                    if (peers.size() >= 12 || !(ip.startsWith(prefix) || socket.getInetAddress().isLoopbackAddress())) {
                        socket.close();
                        continue;
                    }
                    socket.setTcpNoDelay(true);
                    Peer peer = new Peer(socket);
                    // A reconnect starts with the next notification. Replaying a snapshot
                    // can duplicate the last live packet already seen by that client.
                    peers.add(peer);
                    pool.execute(peer);
                }
            } catch (IOException error) {
                if (closed) return;
                Log.w("DmmBridge", "Порт передачи",error);
                try { Thread.sleep(1000); } catch (InterruptedException stopped) { return; }
            }
        }
    }

    void publish(long at, byte[] raw) {
        if (raw != null && raw.length != 11) return;
        byte[] frame = new byte[19];
        if (raw != null) ByteBuffer.wrap(frame).putLong(at).put(raw);
        for (Peer peer : peers) peer.offer(frame);
    }

    void close() {
        closed = true;
        try { if (listener != null) listener.close(); } catch (IOException ignored) {}
        for (Peer peer : peers) peer.close();
        pool.shutdownNow();
    }

    private final class Peer implements Runnable {
        final Socket socket;
        final ArrayBlockingQueue<byte[]> queue = new ArrayBlockingQueue<>(1);
        Peer(Socket socket) { this.socket = socket; }

        void offer(byte[] packet) {
            queue.poll();
            queue.offer(packet);
        }

        public void run() {
            try {
                OutputStream stream = socket.getOutputStream();
                while (!closed) {
                    byte[] packet = queue.poll(1500, TimeUnit.MILLISECONDS);
                    stream.write(packet != null ? packet : new byte[19]);
                }
            } catch (IOException | InterruptedException ignored) {
                // A disconnected screen reconnects on its own.
            } finally {
                peers.remove(this);
                close();
            }
        }

        void close() {
            try { socket.close(); } catch (IOException ignored) {}
        }
    }
}
