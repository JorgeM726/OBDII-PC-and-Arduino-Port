#pragma once
#include <stddef.h>

// Valores calculados (spec §10): lo que el vehículo no reporta y se estima a partir de lo que sí.

namespace obd {

const float kLitersPerGallon = 3.785411784f;

// Consumo de un diésel en L/h (spec §10.1). `fullLoadMm3`: combustible por inyección a plena carga (74 en el 2.5 L de la D-Max).
float dieselLitersPerHour(float rpm, float loadPercent, float fullLoadMm3, float calibration = 1.0f, int cylinders = 4);

// km por galón de este momento. Negativo si no aplica (a menos de 5 km/h se muestra gal/h).
float kmPerGallon(float speedKmh, float litersPerHour);

// Calibración con llenados de tanque. Negativo si no es creíble (fuera de 0.6 a 1.6).
float calibrateFuel(float litersFilled, float litersEstimated);

// Un llenado del tanque, completo o a medias (spec §10.5).
struct Fill {
  float odometer;                          // los km que marcaba el tablero
  float liters;                            // negativo si no se sabe; 0 solo anota el kilometraje
  bool full;
  float measuredKilometers, measuredLiters;  // lo que se llevaba medido en total en ese momento, sin calibrar
};

// Lo que puede quedar en el tanque y para cuánto alcanza, siempre como un rango.
struct TankEstimate {
  float litersLow, litersHigh, kilometersLow, kilometersHigh;
};

struct FuelState {
  int calibrations;     // cuántos tanques sirvieron para calibrar
  float calibration;    // por cuánto se multiplica el consumo estimado
  float error;          // cuánto puede fallar ya calibrado (0.15 = 15 %). Baja con cada tanque que coincide con los demás
  float kmPerLiter;     // medido en la bomba, de lleno a lleno. Negativo si todavía no hay dos
  bool hasTank;         // false si no se ha anotado ningún tanque lleno
  TankEstimate tank;
};

// Lo que sale del historial de llenados, en orden de kilometraje. `measured…`: lo que se lleva medido en total ahora, sin calibrar.
FuelState readFuel(const Fill* fills, size_t count, float measuredKilometers, float measuredLiters, float capacityLiters, float uncalibrated = 1.0f);

// Un frenazo o un acelerón (spec §10.6). `peak` en m/s², negativo al frenar.
struct HarshEvent {
  double time;
  float peak, speedBefore, speedAfter;
};

// Encuentra frenazos y acelerones con la velocidad que reporta el vehículo (spec §10.6).
class HarshDriving {
 public:
  // `seconds`: de cualquier reloj que no retroceda. Devuelve true si uno acaba de terminar, y lo deja en `finished`.
  bool add(double seconds, float speedKmh, HarshEvent& finished);
  // No hay más lecturas por ahora: entrega el que iba en curso.
  bool finish(HarshEvent& finished);

 private:
  struct Reading {
    double time;
    float speed;
  };
  static const int kMaxReadings = 16;  // 1 s a una lectura cada 0.1 s, y margen
  Reading recent_[kMaxReadings];
  int count_ = 0;
  HarshEvent current_ = {0, 0, 0, 0};
  bool active_ = false;
};

// Cuánto se aparta la velocidad que reporta el vehículo de la del GPS (spec §10.7).
class SpeedCheck {
 public:
  // `seconds`: de cualquier reloj que no retroceda. true si la lectura sirvió para comparar.
  bool add(double seconds, float vehicleKmh, float gpsKmh);
  int count() const { return compared_; }
  // GPS ÷ vehículo. Negativo si todavía faltan comparaciones (menos de 60).
  float ratio() const { return compared_ >= 60 ? (float)(gps_ / vehicle_) : -1; }

 private:
  struct Reading {
    double time;
    float speed;
  };
  static const int kMaxReadings = 32;
  Reading recent_[kMaxReadings];
  int readings_ = 0, compared_ = 0;
  double vehicle_ = 0, gps_ = 0;
};

// Acumulado de un viaje a partir de lecturas sueltas (spec §10.3).
class Trip {
 public:
  // `seconds`: de cualquier reloj que no retroceda. double porque un float pierde los decimales tras unas horas.
  void add(double seconds, float rpm, float speedKmh, float litersPerHour);

  double kilometers() const { return kilometers_; }
  double liters() const { return liters_; }
  double seconds() const { return seconds_; }          // con el motor encendido
  double idleSeconds() const { return idleSeconds_; }  // con el motor encendido y detenido
  float maxSpeed() const { return maxSpeed_; }
  float maxRpm() const { return maxRpm_; }
  double averageSpeed() const { return seconds_ > 0 ? kilometers_ / (seconds_ / 3600) : 0; }
  double kmPerGallonAverage() const;  // negativo mientras el combustible sea casi nada

 private:
  bool hasLast_ = false;
  double lastTime_ = 0;
  float lastRpm_ = 0, lastSpeed_ = 0, lastFuel_ = 0;
  double kilometers_ = 0, liters_ = 0, seconds_ = 0, idleSeconds_ = 0;
  float maxSpeed_ = 0, maxRpm_ = 0;
};

// Una revisión que toca cada tantos km o cada tanto tiempo, lo que ocurra primero (spec §10.9).
enum class MaintenanceState : unsigned char { Unknown, Fine, Soon, Due };

struct MaintenanceCheck {
  MaintenanceState state;                       // Unknown si no hay con qué contar
  float progress;                               // 0 = recién hecha, 1 = ya toca. Pasa de 1 si está vencida
  bool byKilometers, byDays;                    // si se cuenta por eso
  float kilometersLeft, daysLeft;               // negativos si se pasó
};

// `every…`: cada cuánto toca; 0 si no va por eso. `…Known`: si se sabe cuánto pasó desde la última vez.
MaintenanceCheck checkMaintenance(float everyKilometers, bool kilometersKnown, float kilometers, float everyDays, bool daysKnown, float days);

// Lo que hay que saber de una caja manual para estimar la marcha (spec §10.4).
struct GearboxSpec {
  const float* ratios;  // de la 1ª en adelante; la directa es 1
  size_t count;
  float minDirect, maxDirect;  // RPM por km/h creíbles en la directa. Entre los dos no debe caber un cambio de marcha
};

// Marcha puesta y giro de la salida de la caja. Aprende sola las RPM por km/h de la marcha directa.
class Gearbox {
 public:
  explicit Gearbox(const GearboxSpec& spec, float direct = 0) : spec_(spec), direct_(direct) {}

  void add(double seconds, float rpm, float speedKmh);

  int gear() const { return gear_; }                      // 0 = no se sabe
  float direct() const { return direct_; }                // 0 = sin aprender
  float outputRpm() const { return direct_ > 0 ? direct_ * speed_ : -1; }  // negativo = sin aprender

 private:
  int match(float rpm, float speed) const;
  void learn(double seconds, float rpm, float speed);

  GearboxSpec spec_;
  float direct_;
  bool hasLast_ = false;
  double lastTime_ = 0;
  float speed_ = 0;
  int match_ = 0, gear_ = 0;
  double windowStart_ = 0, windowSum_ = 0;
  int windowCount_ = 0;
};

enum class ShiftAdvice { None, Up, Down };

// Cuándo conviene subir o bajar una marcha en un diésel de caja manual (spec §10.8). Es para gastar menos: no sabe si viene una cuesta.
class ShiftAdvisor {
 public:
  explicit ShiftAdvisor(const GearboxSpec& spec) : spec_(spec) {}

  // `gear`: la marcha puesta, 0 si no se sabe. `coolant`: °C del refrigerante; sin el dato, cuenta como caliente.
  void add(double seconds, float rpm, float loadPercent, int gear, float coolant = 1000);
  ShiftAdvice advice() const { return advice_; }

 private:
  ShiftAdvice judge(float rpm, float load, float coolant) const;

  GearboxSpec spec_;
  bool hasLast_ = false;
  double lastTime_ = 0, wantedSince_ = 0, shownSince_ = 0;
  int gear_ = 0;
  ShiftAdvice wanted_ = ShiftAdvice::None, advice_ = ShiftAdvice::None;
};

}  // namespace obd
