import { createFileRoute } from "@tanstack/react-router";
import { HullView } from "@/game/HullView";

export const Route = createFileRoute("/")({
  component: HullView,
});
