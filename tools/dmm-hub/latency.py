"""Read-only check of the ZT-300AB relay. Run on a PC in the home LAN."""
import http.client
import socket
import statistics
import struct
import time

HOST = "192.168.1.100"


def ms():
    return time.time_ns() / 1_000_000


def clock_probe():
    conn = http.client.HTTPConnection(HOST, 8798, timeout=4)
    try:
        start = ms()
        conn.request("GET", "/clock")
        wall = int(conn.getresponse().read())
        end = ms()
        return end - start, (start + end) / 2 - wall
    finally:
        conn.close()


def measure(seconds=18):
    rtt, offset = min(clock_probe() for _ in range(10))
    print(f"Минимальное время запроса и ответа {rtt:.1f} мс. Погрешность сверки часов около ±{rtt/2:.1f} мс.")
    delays, gaps = [], []
    previous = None
    with socket.create_connection((HOST, 8799), timeout=4) as conn, conn.makefile("rb") as stream:
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            packet = stream.read(19)
            received = ms()
            if len(packet) != 19:
                raise EOFError("Соединение прервано")
            stamp = struct.unpack_from(">q", packet)[0]
            if stamp and previous:
                gaps.append(stamp - previous)
                delays.append(received - offset - stamp)
            previous = stamp
    if not delays:
        raise SystemExit("Нет последовательных пакетов прибора")
    print(f"Интервалов за {seconds} с — {len(gaps)}")
    for title, values in (("Интервал BLE на Xperia", gaps), ("Передача с Xperia на ПК", delays)):
        print(f"{title} — медиана {statistics.median(values):.1f} мс, максимум {max(values):.1f} мс")


if __name__ == "__main__":
    measure()
