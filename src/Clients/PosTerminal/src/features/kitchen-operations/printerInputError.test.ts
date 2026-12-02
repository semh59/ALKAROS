import { describe, expect, it } from "vitest";
import { printerInputError, type KitchenPrinterInput } from "./models";

const valid: KitchenPrinterInput = { name: "Bar", stationId: "bar", ipAddress: "192.168.1.50", port: 9100, profile: "Default", isActive: true };

describe("printerInputError", () => {
  it("accepts a valid private address", () => {
    expect(printerInputError(valid)).toBeNull();
  });

  it.each([
    ["blank name", { name: "  " }, "Yazıcı adı boş olamaz."],
    ["blank station", { stationId: "  " }, "İstasyon boş olamaz."],
    ["not four numbers", { ipAddress: "192.168.1" }, "Ağ adresi 192.168.1.50 gibi dört sayıdan oluşmalı."],
    ["five numbers", { ipAddress: "192.168.1.1.1" }, "Ağ adresi 192.168.1.50 gibi dört sayıdan oluşmalı."],
    ["octet above 255", { ipAddress: "192.168.1.256" }, "Ağ adresi 192.168.1.50 gibi dört sayıdan oluşmalı."],
    ["host name with a space", { ipAddress: "kasa yazici" }, "Yazıcı adresi IP (192.168.1.50) veya ana bilgisayar adı (host.docker.internal) olmalı."],
    ["mangled address ending in a number", { ipAddress: "192.168.a.1" }, "Yazıcı adresi IP (192.168.1.50) veya ana bilgisayar adı (host.docker.internal) olmalı."],
    ["hex octet notation", { ipAddress: "0x7f.0.0.1" }, "Yazıcı adresi IP (192.168.1.50) veya ana bilgisayar adı (host.docker.internal) olmalı."],
    ["leading-zero octet", { ipAddress: "010.0.0.1" }, "Ağ adresi 192.168.1.50 gibi dört sayıdan oluşmalı."],
    ["label starting with a hyphen", { ipAddress: "a.-b" }, "Yazıcı adresi IP (192.168.1.50) veya ana bilgisayar adı (host.docker.internal) olmalı."],
    ["label ending with a hyphen", { ipAddress: "a-.b" }, "Yazıcı adresi IP (192.168.1.50) veya ana bilgisayar adı (host.docker.internal) olmalı."],
    ["empty label", { ipAddress: "host." }, "Yazıcı adresi IP (192.168.1.50) veya ana bilgisayar adı (host.docker.internal) olmalı."],
    ["172.15 outside the private block", { ipAddress: "172.15.0.1" }, "Ağ adresi işletme ağındaki (192.168.x.x, 10.x.x.x, 172.16-31.x.x) ya da bu bilgisayardaki (127.x.x.x) bir adres olmalı."],
    ["192.167 outside the private block", { ipAddress: "192.167.0.1" }, "Ağ adresi işletme ağındaki (192.168.x.x, 10.x.x.x, 172.16-31.x.x) ya da bu bilgisayardaki (127.x.x.x) bir adres olmalı."],
    ["9.x outside the private block", { ipAddress: "9.0.0.1" }, "Ağ adresi işletme ağındaki (192.168.x.x, 10.x.x.x, 172.16-31.x.x) ya da bu bilgisayardaki (127.x.x.x) bir adres olmalı."],
    ["11.x outside the private block", { ipAddress: "11.0.0.1" }, "Ağ adresi işletme ağındaki (192.168.x.x, 10.x.x.x, 172.16-31.x.x) ya da bu bilgisayardaki (127.x.x.x) bir adres olmalı."],
    ["public address", { ipAddress: "8.8.8.8" }, "Ağ adresi işletme ağındaki (192.168.x.x, 10.x.x.x, 172.16-31.x.x) ya da bu bilgisayardaki (127.x.x.x) bir adres olmalı."],
    ["172.32 outside the private block", { ipAddress: "172.32.0.1" }, "Ağ adresi işletme ağındaki (192.168.x.x, 10.x.x.x, 172.16-31.x.x) ya da bu bilgisayardaki (127.x.x.x) bir adres olmalı."],
    ["192.169 outside the private block", { ipAddress: "192.169.0.1" }, "Ağ adresi işletme ağındaki (192.168.x.x, 10.x.x.x, 172.16-31.x.x) ya da bu bilgisayardaki (127.x.x.x) bir adres olmalı."],
    ["port zero", { port: 0 }, "Port 1 ile 65535 arasında olmalı."],
    ["port above range", { port: 65536 }, "Port 1 ile 65535 arasında olmalı."],
    ["fractional port", { port: 91.5 }, "Port 1 ile 65535 arasında olmalı."],
  ])("names the field for %s", (_label, change, message) => {
    expect(printerInputError({ ...valid, ...change })).toBe(message);
  });

  it.each(["host.docker.internal", "kasa-yazici.lan"])("accepts the host name %s", (ipAddress) => {
    expect(printerInputError({ ...valid, ipAddress })).toBeNull();
  });

  it.each(["localhost", "LOCALHOST", "127.0.0.1", "127.8.9.10"])("accepts the loopback address %s", (ipAddress) => {
    expect(printerInputError({ ...valid, ipAddress })).toBeNull();
  });

  it.each(["10.0.0.1", "172.16.0.1", "172.31.255.254", "192.168.0.1"])("accepts %s", (ipAddress) => {
    expect(printerInputError({ ...valid, ipAddress })).toBeNull();
  });

  it.each([1, 65535])("accepts port %i", (port) => {
    expect(printerInputError({ ...valid, port })).toBeNull();
  });

  it("accepts a host name of exactly 45 characters and refuses 46", () => {
    expect(printerInputError({ ...valid, ipAddress: "a".repeat(45) })).toBeNull();
    expect(printerInputError({ ...valid, ipAddress: "a".repeat(46) })).toBe("Yazıcı adresi IP (192.168.1.50) veya ana bilgisayar adı (host.docker.internal) olmalı.");
  });
});
