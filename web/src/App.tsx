import { Navigate, Route, Routes } from "react-router-dom";
import { GameDetailsPage } from "./pages/GameDetailsPage";
import { LibraryPage } from "./pages/LibraryPage";

export default function App() {
  return (
    <Routes>
      <Route path="/" element={<LibraryPage />} />
      <Route path="/games/:id" element={<GameDetailsPage />} />
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}
