#pragma once
// Capacidades de memoria. Se pueden redefinir antes de incluir ObdReader.h.
// Valores pensados para el UNO R4 WiFi (32 KB de RAM).

#include <stddef.h>
#include <stdint.h>

// Respuesta cruda del adaptador hasta el prompt '>' (una respuesta típica mide menos de 300 bytes).
#ifndef OBD_RX_BUFFER_SIZE
#define OBD_RX_BUFFER_SIZE 1024
#endif

// Bytes máximos de un mensaje OBD reensamblado (VIN = 20, modo 03 con 31 códigos = 64).
#ifndef OBD_MAX_PAYLOAD
#define OBD_MAX_PAYLOAD 64
#endif

// Mensajes (uno por ECU y línea) que se conservan de una respuesta.
#ifndef OBD_MAX_MESSAGES
#define OBD_MAX_MESSAGES 12
#endif

// Mensajes ISO-TP de varias tramas que se pueden reensamblar en paralelo (uno por ECU).
#ifndef OBD_MAX_ISOTP_PENDING
#define OBD_MAX_ISOTP_PENDING 3
#endif

// Lecturas que se guardan del freeze frame.
#ifndef OBD_MAX_FREEZE_READINGS
#define OBD_MAX_FREEZE_READINGS 10
#endif

// "7E8" o "18DAF110" + terminador.
#define OBD_ECU_LEN 9
