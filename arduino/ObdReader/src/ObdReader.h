#pragma once
// ObdReader – lector OBD-II para adaptadores ELM327.
//
// Núcleo portable (sin dependencias de Arduino), con la misma lógica y los mismos vectores
// de prueba que la aplicación de PC (ver spec/PROTOCOL.md en el repositorio).
//
// Transportes (inclúyelos por separado según tu adaptador):
//   #include <ObdBleTransport.h>     // adaptador Bluetooth LE (ArduinoBLE)
//   #include <ObdWifiTransport.h>    // adaptador WiFi (WiFiS3, UNO R4 WiFi)
//   #include <ObdStreamTransport.h>  // ELM327 cableado a un puerto serie (Serial1, …)
// El simulador (obd::SimulatorTransport) viene incluido: sirve para probar sin hardware.

#include "obd/Calc.h"
#include "obd/Dtc.h"
#include "obd/Elm327.h"
#include "obd/Elm327Simulator.h"
#include "obd/MonitorStatus.h"
#include "obd/ObdClient.h"
#include "obd/ObdConfig.h"
#include "obd/ObdDecoders.h"
#include "obd/ObdTransport.h"
#include "obd/Pids.h"
#include "obd/Protocols.h"
#include "obd/ReadOnlyCommands.h"
#include "obd/ResponseParser.h"

#define OBD_READER_VERSION "0.1.0"
