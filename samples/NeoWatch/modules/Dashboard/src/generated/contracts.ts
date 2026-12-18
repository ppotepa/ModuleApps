// Generated from public contracts by generate.mjs
export type EnsureCoverage = {from: string; to: string}
export type GetApproaches = {from: string; to: string}
export type ApproachesResult = {items: Array<{objectId: string; name: string; atUtc: string; distanceKm: number; speedKmPerSecond: number; diameterMinM: number | null; diameterMaxM: number | null}>; isComplete: boolean; lastSyncUtc: string | null; revision: number; source: string}
export type RefreshApproaches = {from: string; to: string}
export type GetOrbit = {objectId: string; atUtc: string}
export type Orbit = {asteroid: Array<Array<number>>; earth: Array<Array<number>>; halfMinutes: number; periodDays: number; inclination: number; eccentricity: number}
export type GetTrajectory = {objectId: string; atUtc: string}
export type Trajectory = {epochUtc: string; halfMinutes: number; periodDays: number; inclinationDegrees: number; eccentricity: number; asteroid: Array<{positionKm: {x: number; y: number; z: number}; velocityKmPerSecond: {x: number; y: number; z: number}}>; earth: Array<{positionKm: {x: number; y: number; z: number}; velocityKmPerSecond: {x: number; y: number; z: number}}>}
export type GetTrack = {objectId: string; atUtc: string}
export type Track = {asteroid: Array<Array<number>>; moon: Array<Array<number>>}
export type GetEncounter = {objectId: string; atUtc: string}
export type Encounter = {epochUtc: string; stepMinutes: number; asteroid: Array<{positionKm: {x: number; y: number; z: number}}>; moon: Array<{positionKm: {x: number; y: number; z: number}}>; moonOrbit: Array<{positionKm: {x: number; y: number; z: number}}>}
