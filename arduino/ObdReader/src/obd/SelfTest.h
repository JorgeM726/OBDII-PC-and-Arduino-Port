#pragma once
// Autoprueba de extremo a extremo contra el simulador. Es el mismo escenario que
// pc/tests/ObdReader.Core.Tests/SimulatorClientTests.cs; corre en la placa (ejemplo SelfTest)
// y en las pruebas de PC (tests/host).

namespace obd {

typedef void (*SelfTestReport)(const char* name, bool passed, const char* detail, void* context);

// Devuelve la cantidad de verificaciones que fallaron (0 = todo bien).
int runSelfTest(SelfTestReport report, void* context);

}  // namespace obd
