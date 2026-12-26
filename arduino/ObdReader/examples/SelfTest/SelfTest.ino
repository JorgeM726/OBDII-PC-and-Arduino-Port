// ObdReader – Autoprueba (no necesita adaptador ni auto)
// Corre el escenario completo contra el simulador incluido en la librería y muestra
// PASA/FALLA por cada verificación. Es el mismo escenario que se prueba en la PC.

#include <ObdReader.h>
#include <obd/SelfTest.h>

void report(const char* name, bool passed, const char* detail, void*) {
  Serial.print(passed ? "  PASA   " : "  FALLA  ");
  Serial.print(name);
  if (detail && *detail) {
    Serial.print("  (");
    Serial.print(detail);
    Serial.print(")");
  }
  Serial.println();
}

void setup() {
  Serial.begin(115200);
  while (!Serial && millis() < 4000) {
  }
  Serial.println("\n=== ObdReader " OBD_READER_VERSION ": autoprueba con simulador ===");
  uint32_t start = millis();
  int failures = obd::runSelfTest(report, nullptr);
  Serial.print("\nResultado: ");
  Serial.print(failures == 0 ? "TODO BIEN" : "HAY FALLAS");
  Serial.print(" (");
  Serial.print(failures);
  Serial.print(" fallas, ");
  Serial.print(millis() - start);
  Serial.println(" ms)");
}

void loop() {}
