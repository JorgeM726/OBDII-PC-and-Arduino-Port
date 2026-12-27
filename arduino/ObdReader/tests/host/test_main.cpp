// Pruebas de la librería ObdReader en la PC (sin Arduino).
// Corre los mismos vectores que pc/tests/ObdReader.Core.Tests/SharedVectorTests.cs
// y la autoprueba con el simulador (obd::runSelfTest).
//
// Uso: obd_tests <ruta a spec>

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <iostream>
#include <sstream>
#include <string>
#include <thread>
#include <vector>

#include "../../src/ObdReader.h"
#include "../../src/obd/SelfTest.h"

// ---------------------------------------------------------------- plataforma de PC

namespace obd {
uint32_t platformMillis() {
  using namespace std::chrono;
  static const auto start = steady_clock::now();
  return static_cast<uint32_t>(duration_cast<milliseconds>(steady_clock::now() - start).count());
}
void platformYield() { std::this_thread::yield(); }
}  // namespace obd

// ---------------------------------------------------------------- utilidades

namespace {

int g_failures = 0;
int g_passed = 0;
std::string g_spec;

std::string trim(const std::string& s) {
  size_t a = s.find_first_not_of(" \t\r\n");
  if (a == std::string::npos) return "";
  size_t b = s.find_last_not_of(" \t\r\n");
  return s.substr(a, b - a + 1);
}

std::vector<std::string> split(const std::string& s, const std::string& sep) {
  std::vector<std::string> parts;
  size_t start = 0;
  while (true) {
    size_t pos = s.find(sep, start);
    if (pos == std::string::npos) {
      parts.push_back(s.substr(start));
      return parts;
    }
    parts.push_back(s.substr(start, pos - start));
    start = pos + sep.size();
  }
}

std::vector<std::vector<std::string>> readVectors(const std::string& file) {
  std::ifstream in(g_spec + "/test-vectors/" + file, std::ios::binary);
  if (!in) {
    std::cerr << "No se pudo abrir " << file << "\n";
    ++g_failures;
    return {};
  }
  std::vector<std::vector<std::string>> rows;
  std::string line;
  while (std::getline(in, line)) {
    if (!line.empty() && line.back() == '\r') line.pop_back();
    std::string t = trim(line);
    if (t.empty() || t[0] == '#') continue;
    std::vector<std::string> fields;
    for (auto& f : split(line, "|")) fields.push_back(trim(f));
    rows.push_back(fields);
  }
  return rows;
}

void expectEqual(const std::string& test, const std::string& expected, const std::string& actual) {
  if (expected == actual) {
    ++g_passed;
    return;
  }
  ++g_failures;
  std::cout << "FALLA " << test << "\n   esperado: " << expected << "\n   obtenido: " << actual << "\n";
}

void expectTrue(const std::string& test, bool condition, const std::string& detail = "") {
  if (condition) {
    ++g_passed;
    return;
  }
  ++g_failures;
  std::cout << "FALLA " << test << (detail.empty() ? "" : "  (" + detail + ")") << "\n";
}

obd::ProtocolFamily family(const std::string& name) {
  if (name == "can11") return obd::ProtocolFamily::Can11;
  if (name == "can29") return obd::ProtocolFamily::Can29;
  if (name == "kwp") return obd::ProtocolFamily::IsoKwp;
  if (name == "j1850") return obd::ProtocolFamily::J1850;
  return obd::ProtocolFamily::Unknown;
}

// Líneas "a / b / c" -> buffer de cadenas consecutivas terminadas en '\0'.
std::string toLines(const std::string& field, size_t& count) {
  std::string buffer;
  count = 0;
  if (field == "-") return buffer;
  for (auto& l : split(field, " / ")) {
    buffer += trim(l);
    buffer.push_back('\0');
    ++count;
  }
  return buffer;
}

size_t parse(const std::string& fam, const std::string& linesField, obd::ObdMessage* out, size_t max) {
  size_t count = 0;
  std::string lines = toLines(linesField, count);
  return obd::parseResponse(lines.data(), count, family(fam), out, max);
}

std::string hex(const uint8_t* data, size_t length) {
  char buffer[256];
  obd::toHex(data, length, buffer, sizeof(buffer));
  return buffer;
}

std::string unescape(const std::string& s) {
  std::string out;
  for (size_t i = 0; i < s.size(); ++i) {
    if (s[i] == '\\' && i + 1 < s.size()) {
      char n = s[i + 1];
      if (n == 'r') { out.push_back('\r'); ++i; continue; }
      if (n == 'n') { out.push_back('\n'); ++i; continue; }
      if (n == '0') { out.push_back('\0'); ++i; continue; }
    }
    out.push_back(s[i]);
  }
  return out;
}

std::vector<uint8_t> fromHex(const std::string& s) {
  std::vector<uint8_t> out(s.size() / 2 + 1);
  int n = obd::fromHex(s.c_str(), out.data(), out.size());
  out.resize(n < 0 ? 0 : static_cast<size_t>(n));
  return out;
}

std::vector<std::vector<std::string>> readCsv(const std::string& file) {
  std::ifstream in(g_spec + "/" + file, std::ios::binary);
  std::vector<std::vector<std::string>> rows;
  std::string line;
  bool header = true;
  while (std::getline(in, line)) {
    if (!line.empty() && line.back() == '\r') line.pop_back();
    if (header) { header = false; continue; }
    if (trim(line).empty()) continue;
    rows.push_back(split(line, ";"));
  }
  return rows;
}

// ---------------------------------------------------------------- vectores

void testDtcDecode() {
  for (auto& f : readVectors("dtc_decode.txt")) {
    auto b = fromHex(f[0]);
    char code[6];
    obd::dtcDecode(b[0], b[1], code);
    expectEqual("dtc_decode " + f[0], f[1], code);
  }
}

void testDtcDescribe() {
  for (auto& f : readVectors("dtc_describe.txt")) {
    char text[160];
    obd::dtcDescribe(f[0].c_str(), text, sizeof(text));
    expectEqual("dtc_describe " + f[0], f[1], text);
  }
}

void testPidDecode() {
  for (auto& f : readVectors("pid_decode.txt")) {
    uint8_t pid = static_cast<uint8_t>(std::stoul(f[0], nullptr, 16));
    auto data = fromHex(f[1]);
    obd::PidReading r;
    obd::pidDecode(pid, data.data(), data.size(), "7E8", r);
    std::string name = "pid_decode " + f[0] + " " + f[1];
    if (f[2].rfind("value:", 0) == 0) {
      double expected = std::stod(f[2].substr(6));
      expectTrue(name, r.hasValue && std::fabs(r.value - expected) < 0.001,
                 r.hasValue ? std::to_string(r.value) : std::string("sin valor: ") + r.text);
    } else if (f[2].rfind("text:", 0) == 0) {
      expectTrue(name + " (sin valor numérico)", !r.hasValue);
      expectEqual(name, f[2].substr(5), r.text);
    } else {
      expectTrue(name + " = none", !r.hasValue);
    }
  }
}

void testParse() {
  for (auto& f : readVectors("parse.txt")) {
    obd::ObdMessage messages[OBD_MAX_MESSAGES];
    size_t n = parse(f[0], f[1], messages, OBD_MAX_MESSAGES);
    std::string actual;
    for (size_t i = 0; i < n; ++i) {
      if (i) actual += " ; ";
      actual += std::string(messages[i].ecu) + "=" + hex(messages[i].payload, messages[i].length);
    }
    expectEqual("parse " + f[1], f[2], n == 0 ? "-" : actual);
  }
}

void testClean() {
  for (auto& f : readVectors("clean.txt")) {
    std::string raw = unescape(f[1]);
    std::vector<char> buffer(raw.begin(), raw.end());
    buffer.push_back('\0');
    size_t lines = 0;
    obd::Elm327::cleanResponse(buffer.data(), raw.size(), f[0].c_str(), &lines);
    std::string actual;
    const char* p = buffer.data();
    for (size_t i = 0; i < lines; ++i, p += std::strlen(p) + 1) {
      if (i) actual += " / ";
      actual += p;
    }
    expectEqual("clean " + f[1], f[2], lines == 0 ? "-" : actual);
  }
}

void testDtcResponse() {
  for (auto& f : readVectors("dtc_response.txt")) {
    obd::ObdMessage messages[OBD_MAX_MESSAGES];
    size_t n = parse(f[0], f[2], messages, OBD_MAX_MESSAGES);
    obd::Dtc dtcs[32];
    uint8_t service = static_cast<uint8_t>(std::stoul(f[1], nullptr, 16));
    size_t count = obd::extractDtcs(messages, n, service, obd::DtcKind::Confirmed, obd::isCanFamily(family(f[0])), dtcs, 32);
    std::string actual;
    for (size_t i = 0; i < count; ++i) {
      if (i) actual += ", ";
      actual += std::string(dtcs[i].code) + "@" + dtcs[i].ecu;
    }
    expectEqual("dtc_response " + f[2], f[3], count == 0 ? "-" : actual);
  }
}

void testVin() {
  for (auto& f : readVectors("vin_response.txt")) {
    obd::ObdMessage messages[OBD_MAX_MESSAGES];
    size_t n = parse(f[0], f[1], messages, OBD_MAX_MESSAGES);
    char vin[32];
    bool ok = obd::extractVin(messages, n, obd::isCanFamily(family(f[0])), vin, sizeof(vin));
    expectEqual("vin " + f[0], f[2], ok ? vin : "-");
  }
}

void testMonitor() {
  for (auto& f : readVectors("monitor.txt")) {
    auto data = fromHex(f[0]);
    obd::MonitorStatus s;
    obd::monitorStatusParse(data.data(), data.size(), "7E8", s);
    char flags[48];
    std::snprintf(flags, sizeof(flags), "MIL=%d COUNT=%u CI=%d", s.milOn ? 1 : 0, s.dtcCount, s.compressionIgnition ? 1 : 0);
    expectEqual("monitor flags " + f[0], f[1], flags);
    std::string available, incomplete;
    for (uint8_t i = 0; i < s.monitorCount; ++i) {
      if (!s.monitors[i].available) continue;
      available += (available.empty() ? "" : ", ") + std::string(s.monitors[i].name);
      if (!s.monitors[i].complete) incomplete += (incomplete.empty() ? "" : ", ") + std::string(s.monitors[i].name);
    }
    expectEqual("monitor available " + f[0], f[2], "AVAILABLE=" + (available.empty() ? std::string("-") : available));
    expectEqual("monitor incomplete " + f[0], f[3], "INCOMPLETE=" + (incomplete.empty() ? std::string("-") : incomplete));
  }
}

void testDpn() {
  for (auto& f : readVectors("dpn.txt")) {
    expectEqual("dpn '" + f[0] + "'", f[1], std::to_string(obd::parseDpn(f[0].c_str())));
  }
}

void testVariantSequence() {
  for (auto& f : readVectors("variant_sequence.txt")) {
    const obd::ProtocolVariant* v = obd::findProtocolVariant(f[0].c_str());
    char sequence[128] = "";
    if (v) obd::protocolVariantSequence(*v, sequence, sizeof(sequence));
    expectEqual("variant_sequence " + f[0], f[1], v ? sequence : "-");
  }
}

void testReadOnly() {
  for (auto& f : readVectors("read_only.txt")) {
    std::string command = unescape(f[0]);
    expectEqual("read_only " + f[0], f[1], obd::isReadOnlyCommand(command.c_str()) ? "SI" : "NO");
    expectEqual("read_only al conectar " + f[0], f[2], obd::isReadOnlyWhileConnecting(command.c_str()) ? "SI" : "NO");
  }
}

// Un número con esa tolerancia, o "-" (negativo) si no aplica.
void expectClose(const std::string& test, const std::string& expected, double actual, double tolerance) {
  bool ok = expected == "-" ? actual < 0 : std::fabs(std::stod(expected) - actual) <= tolerance;
  expectTrue(test, ok, "esperado " + expected + ", obtenido " + std::to_string(actual));
}

void testCalc() {
  for (auto& f : readVectors("fuel_diesel.txt")) {
    float value = obd::dieselLitersPerHour(std::stof(f[0]), std::stof(f[1]), std::stof(f[2]), std::stof(f[3]));
    expectClose("fuel_diesel " + f[0] + " " + f[1], f[4], value, 0.0002);
  }
  for (auto& f : readVectors("km_per_gallon.txt")) {
    expectClose("km_per_gallon " + f[0] + " " + f[1], f[2], obd::kmPerGallon(std::stof(f[0]), std::stof(f[1])), 0.002);
  }
  for (auto& f : readVectors("fuel_calibration.txt")) {
    expectClose("fuel_calibration " + f[0] + " " + f[1], f[2], obd::calibrateFuel(std::stof(f[0]), std::stof(f[1])), 0.0002);
  }
  for (auto& f : readVectors("fuel_log.txt")) {
    std::vector<obd::Fill> fills;
    for (auto& line : f[2] == "-" ? std::vector<std::string>() : split(f[2], " / ")) {
      auto v = split(line, ",");
      fills.push_back({std::stof(v[0]), v[1] == "?" ? -1.0f : std::stof(v[1]), v[2] == "T", std::stof(v[3]), std::stof(v[4])});
    }
    auto now = split(f[3], ",");
    auto state = obd::readFuel(fills.data(), fills.size(), std::stof(now[0]), std::stof(now[1]), std::stof(f[0]), std::stof(f[1]));
    std::string name = "fuel_log " + f[2] + " ahora " + f[3];
    expectTrue(name + " tanques", state.calibrations == std::stoi(f[4]));
    const obd::TankEstimate none = {-1, -1, -1, -1};
    const obd::TankEstimate& tank = state.hasTank ? state.tank : none;
    const double actual[] = {state.calibration, state.error, state.kmPerLiter, tank.litersLow, tank.litersHigh, tank.kilometersLow, tank.kilometersHigh};
    const double tolerance[] = {0.0001, 0.0001, 0.0001, 0.01, 0.01, 0.05, 0.05};
    for (size_t i = 0; i < 7; i++) expectClose(name + " campo " + std::to_string(i + 6), f[i + 5], actual[i], tolerance[i]);
  }
  for (auto& f : readVectors("harsh_events.txt")) {
    obd::HarshDriving harsh;
    std::vector<obd::HarshEvent> found;
    obd::HarshEvent event;
    for (auto& sample : split(f[0], " / ")) {
      auto v = split(sample, ",");
      if (harsh.add(std::stod(v[0]), std::stof(v[1]), event)) found.push_back(event);
    }
    if (harsh.finish(event)) found.push_back(event);
    auto expected = f[1] == "-" ? std::vector<std::string>() : split(f[1], " / ");
    std::string name = "harsh_events " + f[0].substr(0, 40);
    expectTrue(name + " cantidad", expected.size() == found.size());
    for (size_t i = 0; i < expected.size() && i < found.size(); i++) {
      auto e = split(expected[i], ",");
      expectTrue(name + " tipo", (e[0] == "F") == (found[i].peak < 0));
      const double actual[] = {found[i].time, found[i].peak, found[i].speedBefore, found[i].speedAfter};
      for (size_t k = 0; k < 4; k++) expectClose(name + " campo " + std::to_string(k + 2), e[k + 1], actual[k], 0.002);
    }
  }
  for (auto& f : readVectors("speed_check.txt")) {
    obd::SpeedCheck check;
    int used = 0;
    for (auto& sample : split(f[0], " / ")) {
      auto v = split(sample, ",");
      used += check.add(std::stod(v[0]), std::stof(v[1]), std::stof(v[2])) ? 1 : 0;
    }
    expectTrue("speed_check cantidad " + f[1], used == std::stoi(f[1]) && check.count() == used);
    expectClose("speed_check " + f[0].substr(0, 30), f[2], check.ratio(), 0.0002);
  }
  for (auto& f : readVectors("maintenance.txt")) {
    auto number = [&f](size_t i) { return f[i] == "-" ? 0 : std::stof(f[i]); };
    auto check = obd::checkMaintenance(number(0), f[1] != "-", number(1), number(2), f[3] != "-", number(3));
    std::string name = "maintenance " + f[0] + " " + f[1] + " " + f[2] + " " + f[3];
    const char* states[] = {"-", "BIEN", "PRONTO", "TOCA"};
    expectEqual(name, f[7], states[(int)check.state]);
    expectTrue(name + " se cuenta por", check.byKilometers == (f[5] != "-") && check.byDays == (f[6] != "-"));
    if (f[4] != "-") expectClose(name + " progreso", f[4], check.progress, 0.00001);
    expectTrue(name + " km", std::fabs(number(5) - check.kilometersLeft) < 0.01);
    expectTrue(name + " días", std::fabs(number(6) - check.daysLeft) < 0.01);
  }
  for (auto& f : readVectors("trip.txt")) {
    obd::Trip trip;
    for (auto& sample : split(f[0], " / ")) {
      auto v = split(sample, ",");
      trip.add(std::stod(v[0]), std::stof(v[1]), std::stof(v[2]), std::stof(v[3]));
    }
    const double actual[] = {trip.kilometers(), trip.liters(), trip.seconds(), trip.idleSeconds(), trip.maxSpeed(), trip.maxRpm(), trip.kmPerGallonAverage()};
    const double tolerance[] = {0.0001, 0.0001, 0.001, 0.001, 0.001, 0.001, 0.01};
    for (size_t i = 0; i < 7; i++) expectClose("trip " + f[0].substr(0, 40) + " campo " + std::to_string(i + 1), f[i + 1], actual[i], tolerance[i]);
    expectTrue("trip velocidad promedio", std::fabs(trip.averageSpeed() * trip.seconds() - trip.kilometers() * 3600) < 0.01);
  }
  const float ratios[] = {4.008f, 2.301f, 1.427f, 1.000f, 0.745f};
  for (auto& f : readVectors("shift.txt")) {
    obd::ShiftAdvisor advisor({ratios, 5, 26, 33});
    std::string shown;
    for (auto& sample : split(f[0], " / ")) {
      auto v = split(sample, ",");
      if (v.size() > 4) advisor.add(std::stod(v[0]), std::stof(v[1]), std::stof(v[2]), std::stoi(v[3]), std::stof(v[4]));
      else advisor.add(std::stod(v[0]), std::stof(v[1]), std::stof(v[2]), std::stoi(v[3]));
      shown += (shown.empty() ? "" : " ") + std::string(advisor.advice() == obd::ShiftAdvice::Up ? "S" : advisor.advice() == obd::ShiftAdvice::Down ? "B" : "-");
    }
    expectEqual("shift " + f[0], f[1], shown);
  }
  for (auto& f : readVectors("gear.txt")) {
    obd::Gearbox box({ratios, 5, 26, 33}, f[0] == "-" ? 0 : std::stof(f[0]));
    std::string gears;
    double speed = 0;
    for (auto& sample : split(f[1], " / ")) {
      auto v = split(sample, ",");
      box.add(std::stod(v[0]), std::stof(v[1]), std::stof(v[2]));
      speed = std::stod(v[2]);
      gears += (gears.empty() ? "" : " ") + std::to_string(box.gear());
    }
    expectEqual("gear " + f[1].substr(0, 40), f[2], gears);
    expectClose("gear aprendido " + f[1].substr(0, 40), f[3], box.direct() > 0 ? box.direct() : -1, 0.001);
    expectClose("gear salida " + f[1].substr(0, 40), f[3] == "-" ? "-" : std::to_string(std::stod(f[3]) * speed), box.outputRpm(), 0.2);
  }
}

// Adaptador que pierde caracteres como uno real: si le llega algo mientras atiende un comando, descarta el primer
// carácter, contesta "STOPPED" e interpreta el resto como un comando nuevo.
class BusyAdapter : public obd::ObdTransport {
 public:
  std::vector<std::string> understood;  // lo que el adaptador entendió, que puede no ser lo que se envió
  std::string slowCommand;              // no contesta a este comando hasta que lo interrumpen
  std::string lateAnswer;               // si no está vacío, sí contesta, pero tarde (300 ms)
  std::string nextAnswer;               // reemplaza la próxima respuesta
  std::string answerAfterNext;          // reemplaza la siguiente a esa

  explicit BusyAdapter(bool startsBusy = false) : _busy(startsBusy) {}

  bool isConnected() override { return true; }
  const char* description() const override { return "adaptador ocupado"; }

  size_t write(const uint8_t* data, size_t length) override {
    std::string text(reinterpret_cast<const char*>(data), length);
    if (_busy) {
      _busy = false;
      _out += "STOPPED\r\r>";
      text.erase(0, 1);
    }
    std::string command = text.substr(0, text.find('\r'));
    understood.push_back(command);
    if (command == slowCommand) {
      _busy = true;
      _busySince = obd::platformMillis();
      return length;
    }
    _out += nextAnswer.empty() ? "OK\r\r>" : nextAnswer;
    nextAnswer = answerAfterNext;
    answerAfterNext.clear();
    return length;
  }

  int read() override {
    if (_busy && !lateAnswer.empty() && obd::platformMillis() - _busySince > 300) {
      _busy = false;
      _out += lateAnswer;
    }
    // Una pausa entre respuestas: así llegan por Bluetooth.
    if (_out.empty() || obd::platformMillis() - _pauseSince < 15) return -1;
    int c = static_cast<unsigned char>(_out[0]);
    _out.erase(0, 1);
    if (c == '>') _pauseSince = obd::platformMillis();
    return c;
  }

  // Manda algo sin que nadie se lo pida.
  void announce(const std::string& text) { _out += text; }

 private:
  std::string _out;
  bool _busy;
  uint32_t _busySince = 0;
  uint32_t _pauseSince = 0;
};

std::string joined(const std::vector<std::string>& items) {
  std::string out;
  for (auto& i : items) out += (out.empty() ? "" : " ") + i;
  return out;
}

// Los mismos casos que pc/tests/ObdReader.Core.Tests/ResyncTests.cs.
void testResync() {
  typedef obd::Elm327::Status Status;
  {
    BusyAdapter adapter;
    adapter.slowCommand = "0111";
    obd::Elm327 elm(adapter);
    expectTrue("resync: vence el tiempo", elm.send("0111", 50) == Status::Timeout);
    adapter.slowCommand.clear();
    expectTrue("resync: el siguiente comando se envía", elm.send("0146") == Status::Ok);
    expectEqual("resync: nada llega a medias", "0111 TI 0146", joined(adapter.understood));
  }
  {
    BusyAdapter adapter;
    adapter.slowCommand = "0111";
    adapter.lateAnswer = "7E8 03 41 11 34\r\r>";
    obd::Elm327 elm(adapter);
    expectTrue("resync tardío: vence el tiempo", elm.send("0111", 50) == Status::Timeout);
    adapter.nextAnswer = "7E8 03 41 46 40\r\r>";
    expectTrue("resync tardío: ok", elm.send("0146") == Status::Ok);
    expectEqual("resync tardío: no hace falta interrumpir", "0111 0146", joined(adapter.understood));
    expectEqual("resync tardío: la respuesta es la suya", "7E8 03 41 46 40", elm.line(0));
  }
  {
    BusyAdapter adapter(true);  // quedó atendiendo algo de una conexión anterior
    obd::Elm327 elm(adapter);
    adapter.nextAnswer = "?\r\r>";
    expectTrue("reconectar ocupado: lo interrumpe", elm.send("ATZ") == Status::Ok && std::strcmp(elm.line(0), "STOPPED") == 0);
    adapter.nextAnswer = "\r\rELM327 v1.5\r\r>";
    expectTrue("reconectar ocupado: no mezcla las respuestas", elm.send("ATZ") == Status::Ok && std::strcmp(elm.line(0), "ELM327 v1.5") == 0);
  }
  for (const char* notice : {"LV RESET\r\r>", "\r\rELM327 v1.5\r\r>"}) {
    BusyAdapter adapter;
    adapter.slowCommand = "0111";
    adapter.lateAnswer = notice;
    obd::Elm327 elm(adapter);
    expectTrue("reinicio avisado tarde: vence el tiempo", elm.send("0111", 50) == Status::Timeout);
    expectTrue("reinicio avisado tarde: no se pierde", elm.send("0104") == Status::Reset && adapter.understood.size() == 1);
  }
  {
    BusyAdapter adapter;
    obd::Elm327 elm(adapter);
    for (const char* notice : {"LV RESET\r\r>", "\r\rELM327 v1.5\r\r>"}) {
      adapter.nextAnswer = notice;
      expectTrue("reinicio detectado", elm.send("010C") == Status::Reset);
      size_t before = adapter.understood.size();
      expectTrue("tras un reinicio no se consulta", elm.send("0104") == Status::Reset && adapter.understood.size() == before);
      expectTrue("tras un reinicio se puede consultar al adaptador", elm.send("ATRV") == Status::Ok);
      expectTrue("ATZ vuelve a empezar", elm.send("ATZ") == Status::Ok && elm.send("010C") == Status::Ok);
    }
  }
  for (const char* notice : {"LV RESET\r\r>", "\r\rELM327 v1.5\r\r>"}) {
    BusyAdapter adapter;
    obd::Elm327 elm(adapter);
    elm.send("0100");
    adapter.announce(notice);  // se dio marcha y nadie estaba leyendo
    std::this_thread::sleep_for(std::chrono::milliseconds(20));
    expectTrue("reinicio en reposo: se nota antes de consultar", elm.send("0104") == Status::Reset && elm.send("0104") == Status::Reset);
    adapter.announce(notice);
    std::this_thread::sleep_for(std::chrono::milliseconds(20));
    expectTrue("reinicio en reposo: ATZ lo resuelve", elm.send("ATZ") == Status::Ok && elm.send("0104") == Status::Ok);
    expectEqual("reinicio en reposo: lo enviado", "0100 ATZ 0104", joined(adapter.understood));
  }
  {
    BusyAdapter adapter;
    obd::Elm327 elm(adapter);
    elm.setReadOnly(true);
    adapter.nextAnswer = "LV RESET\r\r>";
    expectTrue("un ATZ bloqueado no quita la protección", elm.send("010C") == Status::Reset && elm.send("ATZ") == Status::Blocked &&
                                                             elm.send("0104") == Status::Reset && adapter.understood.size() == 1);
  }
  for (bool restarts : {true, false}) {
    BusyAdapter adapter;
    obd::Elm327 elm(adapter);
    elm.send("0100");
    adapter.slowCommand = "0111";
    elm.send("0111", 50);
    if (restarts) {
      adapter.nextAnswer = "\r\rELM327 v1.5\r\r>";   // el saludo parece la respuesta a ATI
      adapter.answerAfterNext = "ATRV\r12.1V\r\r>";  // pero el eco volvió
    }
    Status status = elm.send("0104");
    expectTrue("reinicio que parece la respuesta a ATI", status == (restarts ? Status::Reset : Status::Ok));
    expectEqual("reinicio que parece la respuesta a ATI: lo enviado", restarts ? "0100 0111 TI ATRV" : "0100 0111 TI ATRV 0104",
                joined(adapter.understood));
  }
  for (const char* command : {"ATZ", "ATD", "ATWS", "ATE1"}) {
    obd::SimulatorTransport simulator;
    obd::Elm327 elm(simulator);
    elm.send("ATE0");
    elm.send("0100");
    elm.send(command);
    expectTrue(std::string("encender el eco a mano no es un reinicio: ") + command,
               elm.send("0100") == Status::Ok && elm.send("010C") == Status::Ok);
  }
  {
    BusyAdapter adapter;
    obd::Elm327 elm(adapter);
    elm.setReadOnly(true);
    expectTrue("solo lectura: separador de lotes", elm.send("0100|04") == Status::Blocked && adapter.understood.empty());
    expectTrue("solo lectura: la configuración no es pública", elm.send("ATSH7E0") == Status::Blocked && adapter.understood.empty());
  }
  {
    BusyAdapter adapter;
    obd::Elm327 elm(adapter);
    elm.send("ATE0");
    elm.send("0100");
    adapter.nextAnswer = std::string("01") + '\0' + "0C\r41 0C 1A F8\r\r>";  // con un byte nulo en medio
    expectTrue("si vuelve el eco, se reinició", elm.send("010C") == Status::Reset && elm.send("0104") == Status::Reset);
  }
  {
    BusyAdapter adapter;
    obd::Elm327 elm(adapter);
    bool ok = true;
    for (const char* command : {"ATE0", "0100", "010C"}) {
      adapter.nextAnswer = std::string(command) + "\rOK\r\r>";
      ok = ok && elm.send(command) == Status::Ok && std::strcmp(elm.line(0), "OK") == 0;
    }
    expectTrue("un adaptador que ignora ATE0 no parece reiniciado", ok);
  }
}

// El simulador, salvo para los comandos cuya respuesta decide la prueba.
class ScriptedAdapter : public obd::SimulatorTransport {
 public:
  std::string command, answer;
  std::vector<std::string> answers;  // respuestas distintas, en orden; después contesta el simulador
  int times = 1000;  // cuántas veces se usa la respuesta del guion
  int skip = 0;      // cuántas veces contesta antes el simulador
  std::vector<std::string> sent;

  size_t write(const uint8_t* data, size_t length) override {
    std::string text(reinterpret_cast<const char*>(data), length);
    text = text.substr(0, text.find('\r'));
    sent.push_back(text);
    if (matches(text) && !answers.empty()) {
      _out += answers.front() + "\r\r>";
      answers.erase(answers.begin());
      return length;
    }
    if (matches(text) && !answer.empty() && skip-- <= 0 && times-- > 0) {
      _out += answer + "\r\r>";
      return length;
    }
    return obd::SimulatorTransport::write(data, length);
  }
  int read() override {
    if (_out.empty()) return obd::SimulatorTransport::read();
    int c = static_cast<unsigned char>(_out[0]);
    _out.erase(0, 1);
    return c;
  }

  std::string start(size_t n) const { return joined(std::vector<std::string>(sent.begin(), sent.begin() + std::min(n, sent.size()))); }

 private:
  bool matches(const std::string& text) const { return (" " + command + " ").find(" " + text + " ") != std::string::npos; }
  std::string _out;
};

// Los mismos casos que pc/tests/ObdReader.Core.Tests/AdapterStateTests.cs.
void testAdapterState() {
  for (const char* first : {"?", "STOPPED"}) {
    ScriptedAdapter adapter;
    adapter.command = "ATZ";
    adapter.answer = first;
    adapter.times = 1;
    obd::ObdClient client(adapter);
    expectTrue("ATZ se repite si no reinició", client.begin() && client.protocol() == 6);
    expectEqual("ATZ se repite si no reinició", "ATZ ATZ ATE0", adapter.start(3));
  }
  {
    ScriptedAdapter adapter;
    adapter.command = "ATZ";
    adapter.answer = "?";
    obd::ObdClient client(adapter);
    expectTrue("sin confirmar el reinicio, ATD", client.begin());
    expectEqual("sin confirmar el reinicio, ATD", "ATZ ATZ ATD ATE0", adapter.start(4));
  }
  {
    ScriptedAdapter adapter;
    adapter.command = "ATZ ATD";
    adapter.answer = "?";
    obd::ObdClient client(adapter);
    expectTrue("si nada lo restablece, no se consulta al vehículo", !client.begin());
    expectEqual("si nada lo restablece, no se consulta al vehículo", "ATZ ATZ ATD", joined(adapter.sent));
  }
  {
    ScriptedAdapter adapter;
    adapter.command = "ATCAF1";
    adapter.answer = "STOPPED";
    adapter.times = 1;
    obd::ObdClient client(adapter);
    expectTrue("un comando interrumpido se repite", client.begin() && std::strlen(client.unsupportedAtCommands()) == 0);
    expectEqual("un comando interrumpido se repite", "2", std::to_string(std::count(adapter.sent.begin(), adapter.sent.end(), "ATCAF1")));
  }
  {
    ScriptedAdapter adapter;
    adapter.command = "0100";
    adapter.answer = "NO DATA";
    adapter.skip = 1;
    adapter.times = 1;
    obd::ObdClient client(adapter);
    expectTrue("el protocolo detectado se confirma con otra sonda", client.begin() && client.protocol() == 6);
    expectTrue("el protocolo detectado se confirma: sigue buscando", std::count(adapter.sent.begin(), adapter.sent.end(), "ATSP6") == 1);
  }
  {
    // Lo que hizo la D-Max: "espera", silencio mientras prepara la respuesta, y luego el VIN.
    ScriptedAdapter adapter;
    adapter.command = "0902";
    adapter.answers = {"7E8 03 7F 09 78", "NO DATA", "7E8 03 7F 09 21"};
    obd::ObdClient client(adapter);
    client.elm().setReadOnly(true);
    bool connected = client.begin();
    adapter.sent.clear();
    char vin[18] = "";
    expectTrue("la ECU pide esperar: se espera", connected && client.readVin(vin, sizeof(vin)));
    expectEqual("la ECU pide esperar: el VIN", "1SIMOBD2PC0000001", vin);
    expectEqual("la ECU pide esperar: lo enviado", "0902 ATAT0 ATSTFF 0902 0902 0902 ATST32 ATAT1", joined(adapter.sent));
  }
  for (const char* refusal : {"7E8 03 7F 09 78", "7E8 03 7F 09 11"}) {
    ScriptedAdapter adapter;
    adapter.command = "0902";
    adapter.answer = refusal;
    obd::ObdClient client(adapter);
    bool connected = client.begin();
    adapter.sent.clear();
    char vin[18];
    bool waits = std::strstr(refusal, "78") != nullptr;
    expectTrue("la ECU nunca contesta el VIN", connected && !client.readVin(vin, sizeof(vin)));
    expectEqual("la ECU nunca contesta el VIN: lo enviado", waits ? "0902 ATAT0 ATSTFF 0902 0902 0902 0902 0902 ATST32 ATAT1" : "0902",
                joined(adapter.sent));
    obd::MonitorStatus status;
    expectTrue("y lo demás sigue funcionando", client.readMonitorStatus(status));
  }
  {
    ScriptedAdapter adapter;
    adapter.command = "0100";
    adapter.answer = "LV RESET";
    obd::ObdClient client(adapter);
    expectTrue("un reinicio al conectar detiene la búsqueda",
               !client.begin(0, nullptr, nullptr, true) && client.lastError() == obd::ObdError::AdapterReset && adapter.sent.size() < 15);
    adapter.sent.clear();
    expectTrue("un reinicio al forzar una variante se conserva",
               !client.beginWithVariant("can11-500-7e0") && client.lastError() == obd::ObdError::AdapterReset);
  }
  {
    ScriptedAdapter adapter;
    adapter.command = "020500";
    adapter.answer = "LV RESET";
    obd::ObdClient client(adapter);
    static obd::FreezeFrame ff;
    expectTrue("un reinicio a mitad del freeze frame es un error",
               client.begin() && !client.readFreezeFrame(ff) && client.lastError() == obd::ObdError::AdapterReset);
    expectTrue("después de un reinicio, begin() vuelve a conectar", client.begin());
  }
  for (const char* line : {"7E8 06 43 02 03 01 04 20 <DATA ERROR", "7E8 06 43 02 03 <RX ERROR"}) {
    ScriptedAdapter adapter;
    adapter.command = "03";
    adapter.answer = line;
    obd::ObdClient client(adapter);
    obd::Dtc dtcs[8];
    bool connected = client.begin();
    expectTrue("una línea dañada es un error", connected && client.readDtcs(dtcs, 8) < 0 && client.lastError() == obd::ObdError::BusError);
    expectEqual("una línea dañada se informa sin sus datos", std::strchr(line, '<'), client.lastErrorText());
  }
}

void testTablesMatchCsv() {
  auto variants = readCsv("protocol-variants.csv");
  expectEqual("tabla variantes: cantidad", std::to_string(variants.size()), std::to_string(obd::kProtocolVariantCount));
  for (size_t i = 0; i < variants.size() && i < obd::kProtocolVariantCount; ++i) {
    const obd::ProtocolVariant& v = obd::kProtocolVariants[i];
    expectEqual("tabla variante " + variants[i][0], variants[i][0] + ";" + variants[i][1] + ";" + variants[i][2] + ";" + variants[i][3],
                std::string(v.id) + ";" + std::to_string(v.base) + ";" + v.commands + ";" + v.name);
  }

  auto dtcs = readCsv("dtc-descriptions.csv");
  expectEqual("tabla DTC: cantidad", std::to_string(dtcs.size()), std::to_string(obd::kDtcDescriptionCount));
  for (auto& row : dtcs) {
    const char* text = obd::dtcTableDescription(row[0].c_str());
    expectEqual("tabla DTC " + row[0], row[1], text ? text : "(falta)");
  }
  auto pids = readCsv("pids.csv");
  expectEqual("tabla PIDs: cantidad", std::to_string(pids.size()), std::to_string(obd::kPidTableCount));
  for (auto& row : pids) {
    const obd::PidInfo* info = obd::pidInfo(static_cast<uint8_t>(std::stoul(row[0], nullptr, 16)));
    std::string actual = info ? std::string(info->name) + ";" + info->unit + ";" + std::to_string(info->decimals) : "(falta)";
    expectEqual("tabla PID " + row[0], row[1] + ";" + row[2] + ";" + row[3], actual);
  }
}

void selfTestReport(const char* name, bool passed, const char* detail, void*) {
  expectTrue(std::string("autoprueba: ") + name, passed, detail ? detail : "");
}

}  // namespace

int main(int argc, char** argv) {
  g_spec = argc > 1 ? argv[1] : "../../../../spec";
  testDtcDecode();
  testDtcDescribe();
  testPidDecode();
  testParse();
  testClean();
  testDtcResponse();
  testVin();
  testMonitor();
  testDpn();
  testVariantSequence();
  testReadOnly();
  testCalc();
  testResync();
  testAdapterState();
  testTablesMatchCsv();
  obd::runSelfTest(selfTestReport, nullptr);

  std::cout << "\n" << (g_failures == 0 ? "Passed!" : "Failed!") << "  - Failed: " << g_failures << ", Passed: " << g_passed
            << "  (C++ / librería Arduino)\n";
  return g_failures == 0 ? 0 : 1;
}
