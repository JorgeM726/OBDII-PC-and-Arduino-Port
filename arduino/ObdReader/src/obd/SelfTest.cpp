#include "SelfTest.h"

#include <stdio.h>
#include <string.h>

#include "Elm327Simulator.h"
#include "ObdClient.h"
#include "SpecTables.h"

namespace obd {

namespace {

// Estáticos: en la placa no caben en la pila (~3.5 KB).
SimulatorTransport& transport() {
  static SimulatorTransport instance;
  return instance;
}

ObdClient& client() {
  static ObdClient instance(transport());
  return instance;
}

struct Runner {
  SelfTestReport report;
  void* context;
  int failures = 0;

  void check(const char* name, bool passed, const char* detail = "") {
    if (!passed) ++failures;
    if (report) report(name, passed, detail, context);
  }
};

bool fresh(bool autoSearchFails = false, uint8_t protocol = 0) {
  transport().reset();
  transport().simulator.autoSearchFails = autoSearchFails;
  return client().begin(protocol);
}

bool hasDtc(const Dtc* dtcs, int count, const char* code, DtcKind kind, const char* ecu = nullptr) {
  for (int i = 0; i < count; ++i) {
    if (strcmp(dtcs[i].code, code) == 0 && dtcs[i].kind == kind && (ecu == nullptr || strcmp(dtcs[i].ecu, ecu) == 0)) {
      return true;
    }
  }
  return false;
}

}  // namespace

int runSelfTest(SelfTestReport report, void* context) {
  Runner r{report, context};
  char detail[64];

  // 1. Detección automática de CAN 11 bits.
  bool ok = fresh();
  snprintf(detail, sizeof(detail), "protocolo %u", client().protocol());
  r.check("Detecta CAN 11 bits (ATSP0)", ok && client().protocol() == 6, detail);
  r.check("Configura el adaptador (ATE0, ATH1)", !transport().simulator.echo && transport().simulator.headers);
  r.check("Lee la versión del adaptador (ATI)", strstr(client().adapterVersion(), "ELM327") != nullptr,
          client().adapterVersion());

  // 2. Búsqueda manual cuando ATSP0 falla (clones).
  ok = fresh(true);
  r.check("Búsqueda manual si ATSP0 falla", ok && client().protocol() == 6);

  // 3. Protocolo forzado incorrecto.
  ok = fresh(false, 3);
  r.check("Protocolo forzado incorrecto da error", !ok && client().lastError() == ObdError::NoProtocol,
          client().lastErrorText());

  // 4. Códigos.
  fresh();
  Dtc dtcs[16];
  int count = client().readDtcs(dtcs, 16);
  snprintf(detail, sizeof(detail), "%d códigos", count);
  r.check("Lee 4 códigos (03/07/0A)", count == 4, detail);
  r.check("P0301 confirmado en 7E8", hasDtc(dtcs, count, "P0301", DtcKind::Confirmed, "7E8"));
  r.check("P0420 confirmado", hasDtc(dtcs, count, "P0420", DtcKind::Confirmed));
  r.check("P0171 pendiente", hasDtc(dtcs, count, "P0171", DtcKind::Pending));
  r.check("P0420 permanente", hasDtc(dtcs, count, "P0420", DtcKind::Permanent));

  // 5. Borrado: solo queda el permanente y la MIL se apaga.
  bool cleared = client().clearDtcs();
  count = client().readDtcs(dtcs, 16);
  MonitorStatus status;
  bool statusOk = client().readMonitorStatus(status);
  r.check("Borrar deja solo el permanente",
          cleared && count == 1 && dtcs[0].kind == DtcKind::Permanent && statusOk && !status.milOn);

  // 5b. Solo lectura (spec §2b): conecta y lee, pero el modo 04 no se envía.
  client().elm().setReadOnly(true);
  ok = fresh();
  cleared = client().clearDtcs();
  bool blocked = !cleared && client().lastError() == ObdError::ReadOnly;
  count = client().readDtcs(dtcs, 16);
  client().elm().setReadOnly(false);
  r.check("Solo lectura: no envía el modo 04", ok && blocked && count == 4);

  // 6. VIN (ISO-TP de varias tramas).
  fresh();
  char vin[18];
  ok = client().readVin(vin, sizeof(vin));
  r.check("Lee el VIN", ok && strcmp(vin, transport().simulator.vin) == 0, ok ? vin : "sin VIN");

  // 7. PIDs soportados y valores.
  PidBitmap supported;
  ok = client().readSupportedPids(supported);
  r.check("PIDs soportados en varios rangos", ok && supported.has(0x0C) && supported.has(0x42) && supported.has(0x5C));
  PidReading reading;
  ok = client().readPid(0x0C, reading);
  snprintf(detail, sizeof(detail), "%d rpm", static_cast<int>(reading.value));
  r.check("RPM dentro de rango", ok && reading.hasValue && reading.value >= 400 && reading.value <= 1300, detail);
  ok = client().readPid(0x05, reading);
  r.check("Temperatura del refrigerante = 88", ok && reading.hasValue && reading.value == 88);

  // 8. Monitores: gana la ECU con la MIL encendida.
  statusOk = client().readMonitorStatus(status);
  r.check("Monitores de la ECU 7E8 con MIL y 2 códigos",
          statusOk && strcmp(status.ecu, "7E8") == 0 && status.milOn && status.dtcCount == 2);

  // 9. Freeze frame.
  static FreezeFrame ff;
  ok = client().readFreezeFrame(ff);
  bool rpm = false, speed = false;
  for (uint8_t i = 0; i < ff.readingCount; ++i) {
    if (ff.readings[i].pid == 0x0C) rpm = ff.readings[i].value == 2450;
    if (ff.readings[i].pid == 0x0D) speed = ff.readings[i].value == 64;
  }
  r.check("Freeze frame de P0301 con 2450 rpm y 64 km/h", ok && ff.hasDtc && strcmp(ff.dtc, "P0301") == 0 && rpm && speed);

  // 10. NO DATA no es un error.
  PidReading none[2];
  int n = client().readPid(0x99, none, 2);
  r.check("NO DATA devuelve 0 lecturas", n == 0);

  // 11. Búsqueda profunda (spec §3b): ECU K-line que exige cabecera física 81 10 F1.
  auto klineCar = []() {
    transport().reset();
    transport().simulator.carProtocol = 5;
    snprintf(transport().simulator.requiredHeader, sizeof(transport().simulator.requiredHeader), "%s", "8110F1");
  };
  klineCar();
  ok = client().begin();
  r.check("K-line con cabecera física falla sin búsqueda profunda", !ok && client().lastError() == ObdError::NoProtocol);

  klineCar();
  ok = client().begin(0, nullptr, nullptr, true);
  const ProtocolVariant* variant = client().activeVariant();
  r.check("Búsqueda profunda encuentra kwp-fast-8110f1",
          ok && variant != nullptr && strcmp(variant->id, "kwp-fast-8110f1") == 0 && client().protocol() == 5,
          variant ? variant->id : client().lastErrorText());
  count = client().readDtcs(dtcs, 16);
  r.check("K-line: lee 4 códigos de la ECU 10", count == 4 && hasDtc(dtcs, count, "P0301", DtcKind::Confirmed, "10"));
  ok = client().readVin(vin, sizeof(vin));
  r.check("K-line: lee el VIN en 5 líneas", ok && strcmp(vin, transport().simulator.vin) == 0, ok ? vin : "sin VIN");

  // 12. ECU CAN que ignora la petición funcional 7DF.
  transport().reset();
  snprintf(transport().simulator.requiredHeader, sizeof(transport().simulator.requiredHeader), "%s", "7E0");
  ok = client().begin(0, nullptr, nullptr, true);
  variant = client().activeVariant();
  r.check("Búsqueda profunda encuentra can11-500-7e0", ok && variant != nullptr && strcmp(variant->id, "can11-500-7e0") == 0,
          variant ? variant->id : client().lastErrorText());

  // 13. Variante forzada.
  klineCar();
  ok = client().beginWithVariant("kwp-fast-8110f1");
  r.check("Variante forzada conecta directo", ok && client().protocol() == 5);
  klineCar();
  ok = client().beginWithVariant("iso-96");
  r.check("Variante forzada incorrecta da error", !ok && client().lastError() == ObdError::NoProtocol);

  return r.failures;
}

}  // namespace obd
