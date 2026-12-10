
const DISCORD_RELEASE_URL = "https://github.com/deticek/Ducky/releases";

const themeToggle = document.getElementById("themeToggle");
const themeIcon = document.getElementById("themeIcon");
const menuToggle = document.getElementById("menuToggle");
const navLinks = document.getElementById("navLinks");
const downloadButton = document.getElementById("downloadButton");

function setTheme(theme) {
    document.documentElement.setAttribute("data-theme", theme);
    localStorage.setItem("ducky-theme", theme);

    if(themeIcon) {
        if(theme === "dark") {
            themeIcon.textContent = "☀";
        } else {
            themeIcon.textContent = "☾";
        }
    }
}

const savedTheme = localStorage.getItem("ducky-theme");

if(savedTheme) {
    setTheme(savedTheme);
} else {
    setTheme("dark");
}

if(themeToggle) {
    themeToggle.addEventListener("click", function() {
        const currentTheme = document.documentElement.getAttribute("data-theme");

        if(currentTheme === "dark") {
            setTheme("light");
        } else {
            setTheme("dark");
        }
    });
}

if(menuToggle && navLinks) {
    menuToggle.addEventListener("click", function() {
        navLinks.classList.toggle("open");

        if(navLinks.classList.contains("open")) {
            menuToggle.textContent = "✕";
        } else {
            menuToggle.textContent = "☰";
        }
    });

    const links = navLinks.querySelectorAll("a");

    links.forEach(function(link) {
        link.addEventListener("click", function() {
            navLinks.classList.remove("open");
            menuToggle.textContent = "☰";
        });
    });
}

if(downloadButton) {
    downloadButton.addEventListener("click", function(event) {
        event.preventDefault();

        window.open(DISCORD_RELEASE_URL, "_blank");
    });
}
