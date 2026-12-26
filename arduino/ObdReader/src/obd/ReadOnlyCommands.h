#pragma once
// Modo de solo lectura (spec §2b): lista de lo único que se puede enviar. Lo que no está se rechaza.

namespace obd {

// true si el comando se puede enviar en cualquier momento: no borra, escribe ni activa nada en el vehículo.
bool isReadOnlyCommand(const char* command);

// Lo anterior más la configuración del adaptador, que solo envía ObdClient por su cuenta.
bool isReadOnlyWhileConnecting(const char* command);

}  // namespace obd
