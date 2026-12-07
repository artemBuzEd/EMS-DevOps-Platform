"use client";

import { createContext } from "react";

// pages call this after moderating so the sidebar count stays right
export const ReviewCountRefresh = createContext<() => void>(() => {});
