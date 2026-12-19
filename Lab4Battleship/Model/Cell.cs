namespace Lab4Battleship.Model;
public enum Cell { Empty, Ship, Miss, Hit }
public enum ShotResult { Miss, Hit, Sunk }
public enum GameState { Menu, Setup, Lobby, Playing, Won, Lost }