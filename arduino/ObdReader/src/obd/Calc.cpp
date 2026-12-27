#include "Calc.h"

#include <math.h>
#include <stddef.h>

namespace obd {

namespace {

const float kMinSpeed = 5;
const float kMaxKmPerGallon = 200;
const double kMaxGapSeconds = 5;

const float kGearMinSpeed = 15;
const float kGearMinRpm = 900;  // en neutral o con el embrague pisado, el ralentí imitaría una marcha
const float kGearTolerance = 0.10f;
const float kLearnMinSpeed = 40;  // más despacio, el km/h entero que da el auto es demasiado grueso
const double kLearnTolerance = 0.03;
const double kLearnSeconds = 4;
const int kLearnSamples = 5;
const float kLearnWeight = 0.2f;

// Cuánto del combustible máximo puede inyectar el motor a cada RPM.
struct Point {
  float rpm, share;
};
const Point kFullLoad[] = {{700, 0.50f}, {1000, 0.65f}, {1400, 0.90f}, {1800, 1.00f}, {2800, 1.00f}, {3600, 0.95f}};
const size_t kFullLoadCount = sizeof(kFullLoad) / sizeof(kFullLoad[0]);

float fullLoadShare(float rpm) {
  if (rpm <= kFullLoad[0].rpm) return kFullLoad[0].share;
  for (size_t i = 1; i < kFullLoadCount; i++) {
    const Point& low = kFullLoad[i - 1];
    const Point& high = kFullLoad[i];
    if (rpm <= high.rpm) return low.share + (high.share - low.share) * (rpm - low.rpm) / (high.rpm - low.rpm);
  }
  return kFullLoad[kFullLoadCount - 1].share;
}

template <typename T>
T larger(T a, T b) {
  return a > b ? a : b;
}

}  // namespace

float dieselLitersPerHour(float rpm, float loadPercent, float fullLoadMm3, float calibration, int cylinders) {
  if (rpm <= 0 || loadPercent <= 0) return 0;
  float load = (loadPercent > 100 ? 100 : loadPercent) / 100;
  float injectionsPerHour = rpm * 60 * cylinders / 2;
  return calibration * injectionsPerHour * load * fullLoadMm3 * fullLoadShare(rpm) / 1e6f;
}

float kmPerGallon(float speedKmh, float litersPerHour) {
  if (speedKmh < kMinSpeed) return -1;
  if (litersPerHour <= 0) return kMaxKmPerGallon;
  float value = speedKmh / (litersPerHour / kLitersPerGallon);
  return value > kMaxKmPerGallon ? kMaxKmPerGallon : value;
}

float calibrateFuel(float litersFilled, float litersEstimated) {
  float ratio = litersEstimated > 0 ? litersFilled / litersEstimated : 0;
  return ratio >= 0.6f && ratio <= 1.6f ? ratio : -1;
}

namespace {

// Lo recorrido y lo cargado desde el lleno anterior hasta ese. false si no hay otro antes o no es creíble.
bool readTank(const Fill* fills, size_t index, float& kilometers, float& liters) {
  liters = 0;
  for (size_t i = index + 1; i-- > 0;) {
    if (i < index && fills[i].full) {
      kilometers = fills[index].odometer - fills[i].odometer;
      return liters > 0 && kilometers / liters >= 4 && kilometers / liters <= 20;
    }
    if (fills[i].liters < 0) return false;
    liters += fills[i].liters;
  }
  return false;
}

// Lo cargado que se gastó leyendo, y lo que se había estimado, entre dos llenos. false si no sirve para calibrar.
bool compareTank(const Fill& from, const Fill& to, float kilometers, float liters, float uncalibrated, float& seen, float& guessed) {
  float coverage = (to.measuredKilometers - from.measuredKilometers) / kilometers;
  guessed = to.measuredLiters - from.measuredLiters;
  seen = liters * (coverage < 1 ? coverage : 1);
  return coverage >= 0.25f && coverage <= 1.1f && calibrateFuel(seen, guessed * uncalibrated) > 0;
}

}  // namespace

FuelState readFuel(const Fill* fills, size_t count, float measuredKilometers, float measuredLiters, float capacityLiters, float uncalibrated) {
  const float kFirstError = 0.15f, kFirstWeight = 2, kMinError = 0.05f, kUncalibratedError = 0.30f, kReserve = 0.10f, kPriorKilometers = 200;
  FuelState state = {0, uncalibrated, kUncalibratedError, -1, false, {0, 0, 0, 0}};
  float filled = 0, estimated = 0, pumpKilometers = 0, pumpLiters = 0;
  size_t lastFull = 0;
  for (size_t i = 0; i < count; i++) {
    if (!fills[i].full) continue;
    float kilometers = 0, liters = 0, seen = 0, guessed = 0;
    if (readTank(fills, i, kilometers, liters)) {
      pumpKilometers += kilometers;
      pumpLiters += liters;
      if (compareTank(fills[lastFull], fills[i], kilometers, liters, uncalibrated, seen, guessed)) {
        state.calibrations++;
        filled += seen;
        estimated += guessed;
      }
    }
    lastFull = i;
    state.hasTank = true;
  }
  if (state.calibrations > 0) {
    state.calibration = filled / estimated;
    // Cuánto se apartan los tanques entre sí. El primero pesa como dos que se apartaron 15 %.
    float scatter = 0;
    for (size_t i = 0, previous = 0; i < count; i++) {
      if (!fills[i].full) continue;
      float kilometers = 0, liters = 0, seen = 0, guessed = 0;
      if (readTank(fills, i, kilometers, liters) && compareTank(fills[previous], fills[i], kilometers, liters, uncalibrated, seen, guessed)) {
        float apart = seen / (guessed * state.calibration) - 1;
        scatter += apart * apart;
      }
      previous = i;
    }
    float error = sqrtf((kFirstError * kFirstError * kFirstWeight + scatter) / (kFirstWeight + state.calibrations - 1));
    state.error = error < kMinError ? kMinError : error > kUncalibratedError ? kUncalibratedError : error;
  }
  if (pumpLiters > 0) state.kmPerLiter = pumpKilometers / pumpLiters;
  if (!state.hasTank) return state;

  // El rendimiento conocido pesa como 200 km frente a lo medido con este tanque: una bajada larga no debe duplicar la autonomía.
  const Fill& full = fills[lastFull];
  float error = state.error;
  float known = state.kmPerLiter > 0 ? state.kmPerLiter
      : measuredKilometers >= 20 && measuredLiters > 0 ? measuredKilometers / (measuredLiters * state.calibration) : 0;
  float economy = known > 0 ? (measuredKilometers - full.measuredKilometers + kPriorKilometers) /
      ((measuredLiters - full.measuredLiters) * state.calibration + kPriorKilometers / known) : 0;

  // Dos cuentas a la vez, la que gasta de más y la que gasta de menos: lo cargado a medias se suma sin duda.
  float most = 0, least = 0;
  for (size_t i = lastFull; i < count; i++) {
    bool isLast = i + 1 == count;
    float kilometers = (isLast ? measuredKilometers : fills[i + 1].measuredKilometers) - fills[i].measuredKilometers;
    float used = larger(0.0f, (isLast ? measuredLiters : fills[i + 1].measuredLiters) - fills[i].measuredLiters) * state.calibration;
    if (!isLast && economy > 0) used += larger(0.0f, fills[i + 1].odometer - fills[i].odometer - kilometers) / economy;  // lo no leído
    most += used * (1 + error);
    least += used * (1 - error);
    if (!isLast) {
      float loaded = larger(0.0f, fills[i + 1].liters);
      most = larger(0.0f, most - loaded);
      least = larger(0.0f, least - loaded);
    }
  }
  float low = larger(0.0f, capacityLiters - most), high = larger(0.0f, capacityLiters - least), reserve = capacityLiters * kReserve;
  // Si gasta más de lo estimado, también rinde menos.
  state.tank = {low, high, larger(0.0f, low - reserve) * economy / (1 + error), larger(0.0f, high - reserve) * economy / (1 - error)};
  return state;
}

bool HarshDriving::finish(HarshEvent& finished) {
  bool had = active_;
  if (had) finished = current_;
  active_ = false;
  count_ = 0;
  return had;
}

bool HarshDriving::add(double seconds, float speedKmh, HarshEvent& finished) {
  const float kBraking = 3.0f, kAccelerating = 2.0f;
  // La velocidad viene en km/h enteros: en menos de 1 s, el redondeo parecería un tirón.
  const double kWindow = 1.0, kMaxGap = 2.0, kMinStep = 0.1, kTolerance = 1e-9;
  bool ended = false;
  if (count_ > 0) {
    double elapsed = seconds - recent_[count_ - 1].time;
    if (elapsed < kMinStep - kTolerance) return false;
    if (elapsed > kMaxGap) ended = finish(finished);
  }
  if (count_ == kMaxReadings) {
    for (int i = 1; i < count_; i++) recent_[i - 1] = recent_[i];
    count_--;
  }
  recent_[count_++] = {seconds, speedKmh};
  int first = 0;
  while (first + 1 < count_ && seconds - recent_[first + 1].time >= kWindow - kTolerance) first++;
  if (first > 0) {
    for (int i = first; i < count_; i++) recent_[i - first] = recent_[i];
    count_ -= first;
  }
  const Reading& from = recent_[0];
  if (seconds - from.time < kWindow - kTolerance) return ended;
  float rate = (float)((speedKmh - from.speed) / 3.6 / (seconds - from.time));
  float strength = rate < 0 ? -rate : rate;
  if (active_) {
    bool braking = current_.peak < 0;
    // Sigue mientras no baje de la mitad: un frenazo no se parte en dos por un instante más suave.
    if ((rate < 0) == braking && strength >= (braking ? kBraking : kAccelerating) / 2) {
      current_.speedAfter = speedKmh;
      if (strength > (braking ? -current_.peak : current_.peak)) current_.peak = rate;
      return ended;
    }
    finished = current_;
    active_ = false;
    ended = true;
  }
  if (rate <= -kBraking || rate >= kAccelerating) {
    current_ = {from.time, rate, from.speed, speedKmh};
    active_ = true;
  }
  return ended;
}

bool SpeedCheck::add(double seconds, float vehicleKmh, float gpsKmh) {
  const double kSteadySeconds = 3, kMaxGap = 2, kTolerance = 1e-9;
  if (readings_ > 0 && seconds - recent_[readings_ - 1].time > kMaxGap) readings_ = 0;
  if (readings_ == kMaxReadings) {
    for (int i = 1; i < readings_; i++) recent_[i - 1] = recent_[i];
    readings_--;
  }
  recent_[readings_++] = {seconds, vehicleKmh};
  while (readings_ > 1 && seconds - recent_[1].time >= kSteadySeconds - kTolerance) {
    for (int i = 1; i < readings_; i++) recent_[i - 1] = recent_[i];
    readings_--;
  }
  float lowest = vehicleKmh, highest = vehicleKmh;
  for (int i = 0; i < readings_; i++) {
    if (recent_[i].speed < lowest) lowest = recent_[i].speed;
    highest = larger(highest, recent_[i].speed);
  }
  // El GPS llega con retraso: solo se compara cuando la velocidad lleva un rato igual.
  bool steady = seconds - recent_[0].time >= kSteadySeconds - kTolerance && highest - lowest <= 2;
  if (!steady || vehicleKmh < 40 || gpsKmh / vehicleKmh < 0.8f || gpsKmh / vehicleKmh > 1.2f) return false;
  vehicle_ += vehicleKmh;
  gps_ += gpsKmh;
  compared_++;
  return true;
}

MaintenanceCheck checkMaintenance(float everyKilometers, bool kilometersKnown, float kilometers, float everyDays, bool daysKnown, float days) {
  const float kSoonKilometers = 1000, kSoonDays = 30, kSoonShare = 0.2f;
  MaintenanceCheck check = {MaintenanceState::Unknown, 0, everyKilometers > 0 && kilometersKnown, everyDays > 0 && daysKnown, 0, 0};
  if (!check.byKilometers && !check.byDays) return check;
  check.state = MaintenanceState::Fine;
  auto count = [&](float every, float passed, float soon, float& left) {
    left = every - passed;
    check.progress = larger(check.progress, passed / every);
    if (left <= 0) check.state = MaintenanceState::Due;
    else if (check.state == MaintenanceState::Fine && left <= soon && left <= every * kSoonShare) check.state = MaintenanceState::Soon;
  };
  if (check.byKilometers) count(everyKilometers, kilometers, kSoonKilometers, check.kilometersLeft);
  if (check.byDays) count(everyDays, days, kSoonDays, check.daysLeft);
  return check;
}

void Trip::add(double seconds, float rpm, float speedKmh, float litersPerHour) {
  maxSpeed_ = larger(maxSpeed_, speedKmh);
  maxRpm_ = larger(maxRpm_, rpm);
  double elapsed = seconds - lastTime_;
  if (hasLast_ && elapsed > 0 && elapsed <= kMaxGapSeconds && lastRpm_ > 0) {
    double hours = elapsed / 3600;
    kilometers_ += (lastSpeed_ + speedKmh) / 2 * hours;
    liters_ += (lastFuel_ + litersPerHour) / 2 * hours;
    seconds_ += elapsed;
    if (lastSpeed_ <= 0 && speedKmh <= 0) idleSeconds_ += elapsed;
  }
  hasLast_ = true;
  lastTime_ = seconds;
  lastRpm_ = rpm;
  lastSpeed_ = speedKmh;
  lastFuel_ = litersPerHour;
}

double Trip::kmPerGallonAverage() const {
  return liters_ >= 0.02 ? kilometers_ / (liters_ / static_cast<double>(kLitersPerGallon)) : -1;
}

void Gearbox::add(double seconds, float rpm, float speedKmh) {
  if (hasLast_ && seconds == lastTime_) return;  // la misma lectura dos veces
  if (!hasLast_ || seconds - lastTime_ > kMaxGapSeconds || seconds < lastTime_) match_ = windowCount_ = 0;
  hasLast_ = true;
  lastTime_ = seconds;
  speed_ = speedKmh;
  learn(seconds, rpm, speedKmh);

  int now = match(rpm, speedKmh);
  gear_ = now == match_ ? now : 0;  // dos lecturas seguidas: al cambiar, las RPM pasan por las de otras marchas
  match_ = now;
}

int Gearbox::match(float rpm, float speed) const {
  if (direct_ <= 0 || speed < kGearMinSpeed || rpm < kGearMinRpm) return 0;
  int best = 0;
  float bestError = kGearTolerance;
  for (size_t i = 0; i < spec_.count; i++) {
    float error = fabsf(rpm / speed / (direct_ * spec_.ratios[i]) - 1);
    if (error <= bestError) {
      best = static_cast<int>(i) + 1;
      bestError = error;
    }
  }
  return best;
}

// A velocidad estable, en cualquier marcha, solo una de ellas da un valor creíble para la directa. Se aprende cuando ese valor se
// repite varios segundos.
void Gearbox::learn(double seconds, float rpm, float speed) {
  float candidate = 0;
  if (speed >= kLearnMinSpeed && rpm >= kGearMinRpm) {
    for (size_t i = 0; i < spec_.count && candidate == 0; i++) {
      float value = rpm / speed / spec_.ratios[i];
      if (value >= spec_.minDirect && value <= spec_.maxDirect) candidate = value;
    }
  }
  if (candidate == 0) {
    windowCount_ = 0;
    return;
  }
  if (windowCount_ == 0 || fabs(candidate / (windowSum_ / windowCount_) - 1) > kLearnTolerance) {
    windowStart_ = seconds;
    windowSum_ = candidate;
    windowCount_ = 1;
    return;
  }
  windowSum_ += candidate;
  windowCount_++;
  if (seconds - windowStart_ >= kLearnSeconds && windowCount_ >= kLearnSamples) {
    float learned = static_cast<float>(windowSum_ / windowCount_);
    direct_ = direct_ > 0 ? direct_ + (learned - direct_) * kLearnWeight : learned;
    windowCount_ = 0;
  }
}

void ShiftAdvisor::add(double seconds, float rpm, float loadPercent, int gear, float coolant) {
  const double kHoldSeconds = 2, kKeepSeconds = 2;
  if (gear != gear_ || !hasLast_ || seconds < lastTime_ || seconds - lastTime_ > kMaxGapSeconds) {
    // Lo que se dijo era de otra marcha, o de hace rato.
    advice_ = wanted_ = ShiftAdvice::None;
    gear_ = gear;
  }
  hasLast_ = true;
  lastTime_ = seconds;
  ShiftAdvice wanted = judge(rpm, loadPercent, coolant);
  if (wanted != wanted_) {
    wanted_ = wanted;
    wantedSince_ = seconds;
  }
  if (wanted_ == advice_) return;
  if (wanted_ != ShiftAdvice::None && seconds - wantedSince_ >= kHoldSeconds) {
    advice_ = wanted_;
    shownSince_ = seconds;
  } else if (advice_ != ShiftAdvice::None && seconds - shownSince_ >= kKeepSeconds) {
    advice_ = ShiftAdvice::None;
  }
}

ShiftAdvice ShiftAdvisor::judge(float rpm, float load, float coolant) const {
  int gears = static_cast<int>(spec_.count);
  if (gear_ < 1 || gear_ > gears) return ShiftAdvice::None;
  if (gear_ > 1 && rpm < 1350 && load >= 80) return ShiftAdvice::Down;
  if (gear_ == gears || load < 10) return ShiftAdvice::None;  // con menos carga va frenando con el motor
  // Con la misma potencia a menos vueltas, cada inyección lleva más: la carga sube. Y a pocas RPM el máximo también es menor.
  float after = rpm * spec_.ratios[gear_] / spec_.ratios[gear_ - 1];
  float loadAfter = load * rpm * fullLoadShare(rpm) / (after * fullLoadShare(after));
  return after >= 1250 + (coolant < 60 ? 250 : 0) && loadAfter <= 70 ? ShiftAdvice::Up : ShiftAdvice::None;
}

}  // namespace obd
